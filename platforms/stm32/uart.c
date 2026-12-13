#include "nilframework_platform.h"
#include "uart_internal.h"
#if !defined(NILFRAMEWORK_STM32)
#error STM32 UART backend selected for another platform
#endif
#include "nilframework_stm32_hal.h"
extern uintptr_t hx_irq_lock(int);
extern void hx_irq_unlock(uintptr_t, int);
extern void *hex_devices_gpio_port(int);
static UART_HandleTypeDef *handles[4];
static HexUartState *states[4];
uintptr_t hx_uart_lock(int isr) { return hx_irq_lock(isr); }
void hx_uart_unlock(uintptr_t saved, int isr) { hx_irq_unlock(saved, isr); }
static int error(HAL_StatusTypeDef e) {
  return e == HAL_OK ? 0 : e == HAL_TIMEOUT ? UX_TIMEOUT : UX_IO;
}
static int arm(UART_HandleTypeDef *, HexUartState *);
int hx_uart_route(const HexUartRoute *r) {
  UART_HandleTypeDef *h = r->instance;
  return h && IS_UART_INSTANCE(h->Instance) && r->alternate <= 15 &&
                 r->clock_hz && hex_devices_gpio_port(r->tx) &&
                 hex_devices_gpio_port(r->rx) &&
                 (r->rts < 0 || hex_devices_gpio_port(r->rts)) &&
                 (r->cts < 0 || hex_devices_gpio_port(r->cts))
             ? 0
             : UX_ARGUMENT;
}
int hx_uart_same(const HexUartRoute *a, const HexUartRoute *b) {
  return ((UART_HandleTypeDef *)a->instance)->Instance ==
         ((UART_HandleTypeDef *)b->instance)->Instance;
}
int hx_uart_validate(const HexUartRoute *r, const HexUartSettings *s) {
#if HX_STM32_MODERN && defined(IS_LPUART_INSTANCE)
  /* LPUART uses a different divider; do not accept it using USART limits. */
  if (IS_LPUART_INSTANCE(((UART_HandleTypeDef *)r->instance)->Instance))
    return UX_UNSUPPORTED;
#endif
  if (s->invert || s->stop == 3 || s->bits < 7 ||
      (s->bits == 7 && s->parity == 0) || s->baud < 300 || s->baud > 3000000)
    return UX_UNSUPPORTED;
  uint32_t div = r->clock_hz / (uint32_t)s->baud;
  return div >= 16 && div <= 65535 ? 0 : UX_UNSUPPORTED;
}
int hx_uart_configure(const HexUartRoute *r, HexUartState *s,
                      const HexUartSettings *c) {
  UART_HandleTypeDef *h = r->instance;
  if (s->installed) {
    s->closing = 1;
    int e = error(HAL_UART_AbortReceive(h));
    if (e < 0)
      return e;
  }
  h->Init.BaudRate = (uint32_t)c->baud;
  h->Init.WordLength =
      c->bits == 8 && c->parity ? UART_WORDLENGTH_9B : UART_WORDLENGTH_8B;
  h->Init.StopBits = c->stop == 1 ? UART_STOPBITS_1 : UART_STOPBITS_2;
  h->Init.Parity = c->parity == 1   ? UART_PARITY_ODD
                   : c->parity == 2 ? UART_PARITY_EVEN
                                    : UART_PARITY_NONE;
  h->Init.Mode = UART_MODE_TX_RX;
  h->Init.HwFlowCtl =
      c->handshake == 2 ? UART_HWCONTROL_RTS_CTS : UART_HWCONTROL_NONE;
  h->Init.OverSampling = UART_OVERSAMPLING_16;
  int e = error(HAL_UART_Init(h));
  if (e < 0)
    return e;
  s->closing = 0;
  return s->installed ? arm(h, s) : 0;
}
static int arm(UART_HandleTypeDef *h, HexUartState *s) {
  int e = error(HAL_UART_Receive_IT(h, &s->byte, 1));
  if (e < 0)
    hex_uart_rx(s->token, 0, HEX_UART_DRIVER);
  return e;
}
int hx_uart_open(const HexUartRoute *r, HexUartState *s,
                 const HexUartSettings *c) {
  int slot = -1;
  for (int i = 0; i < 4; i++) {
    if (handles[i] &&
        handles[i]->Instance == ((UART_HandleTypeDef *)r->instance)->Instance)
      return UX_BUSY;
    if (!handles[i] && slot < 0)
      slot = i;
  }
  if (slot < 0)
    return UX_LIMIT;
  s->configured = 1;
  int e = hx_uart_configure(r, s, c);
  if (e < 0)
    return e;
  int pins[4] = {r->tx, r->rx, r->rts, r->cts};
  for (int i = 0; i < 4; i++)
    if (pins[i] >= 0) {
      GPIO_InitTypeDef g = {.Pin = 1u << (pins[i] % 16),
                            .Mode = GPIO_MODE_AF_PP,
                            .Pull = GPIO_PULLUP,
                            .Speed = GPIO_SPEED_FREQ_HIGH,
                            .Alternate = r->alternate};
      HAL_GPIO_Init(hex_devices_gpio_port(pins[i]), &g);
    }
  handles[slot] = r->instance;
  states[slot] = s;
  s->installed = 1;
  return arm(handles[slot], s);
}
int hx_uart_close(const HexUartRoute *r, HexUartState *s) {
  if (!s->configured)
    return 0;
  s->closing = 1;
  UART_HandleTypeDef *h = r->instance;
  int e = error(HAL_UART_Abort(h));
  if (e < 0)
    return e;
  e = error(HAL_UART_DeInit(h));
  if (e < 0)
    return e;
  for (int i = 0; i < 4; i++)
    if (states[i] == s) {
      states[i] = NULL;
      handles[i] = NULL;
    }
  int pins[4] = {r->tx, r->rx, r->rts, r->cts};
  for (int i = 0; i < 4; i++)
    if (pins[i] >= 0)
      HAL_GPIO_DeInit(hex_devices_gpio_port(pins[i]), 1u << (pins[i] % 16));
  s->configured = s->installed = 0;
  return 0;
}
static int errors(UART_HandleTypeDef *h) {
  uint32_t e = HAL_UART_GetError(h);
  return (e & HAL_UART_ERROR_ORE ? HEX_UART_OVERFLOW : 0) |
         (e & HAL_UART_ERROR_PE ? HEX_UART_PARITY : 0) |
         (e & (HAL_UART_ERROR_FE | HAL_UART_ERROR_NE) ? HEX_UART_FRAME : 0);
}
void hex_stm32_uart_rx_complete(void *handle) {
  for (int i = 0; i < 4; i++)
    if (handles[i] == handle) {
      HexUartState *s = states[i];
      if (s->closing)
        return;
      hex_uart_rx(s->token, s->byte, errors(handles[i]));
      arm(handles[i], s);
      return;
    }
}
void hex_stm32_uart_error(void *handle) {
  for (int i = 0; i < 4; i++)
    if (handles[i] == handle) {
      HexUartState *s = states[i];
      if (s->closing)
        return;
      int e = errors(handles[i]);
      /* RxCpltCallback already reported the line error and re-armed reception.
       * HAL may then issue ErrorCallback after Receive_IT cleared ErrorCode. */
      if (!e && handles[i]->RxState == HAL_UART_STATE_BUSY_RX)
        return;
      hex_uart_rx(s->token, 0, e ? e : HEX_UART_DRIVER);
      if (handles[i]->RxState == HAL_UART_STATE_READY)
        arm(handles[i], s);
      return;
    }
}
int hx_uart_write(const HexUartRoute *r, HexUartState *s, const uint8_t *data,
                  int n) {
  (void)s;
  UART_HandleTypeDef *h = r->instance;
  int sent = 0;
  while (sent < n && __HAL_UART_GET_FLAG(h, UART_FLAG_TXE))
#if HX_STM32_MODERN
    h->Instance->TDR=data[sent++];
#else
    h->Instance->DR=data[sent++];
#endif
  return sent;
}
int hx_uart_busy(const HexUartRoute *r, HexUartState *s) {
  (void)s;
  return __HAL_UART_GET_FLAG((UART_HandleTypeDef *)r->instance, UART_FLAG_TC)
             ? 0
             : 1;
}
void hx_uart_service(const HexUartRoute *r, HexUartState *s) {
  (void)r;
  (void)s;
}
void hx_uart_wait(void) { HAL_Delay(1); }
