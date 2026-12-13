#include "nilframework_uart.h"
#include "uart_sdk.h"
static unsigned faults;
static int hold, units, txcount, delayed = -1, loopback;
void model_loopback(int value) { loopback = value; }
void model_delayed(int b) { delayed = b; }
void model_tick(unsigned);
static void wait_tick(unsigned n) {
  model_tick(n);
  if (delayed >= 0) {
    int b = delayed;
    delayed = -1;
    model_inject(b, 0);
  }
}
static uint8_t tx[4096];
int model_uart_fault(int n) {
  unsigned b = 1u << n;
  if (faults & b) {
    faults &= ~b;
    return 1;
  }
  return 0;
}
void model_fault(int n) { faults |= 1u << n; }
void model_hold(int value) { hold = value; }
int model_units(void) { return units; }
int model_tx_count(void) { return txcount; }
int model_tx_byte(int i) { return i >= 0 && i < txcount ? tx[i] : -1; }
static void sent(int b) {
  if (txcount < 4096)
    tx[txcount++] = (uint8_t)b;
  if (loopback)
    model_inject(b, 0);
}
#if defined(NILFRAMEWORK_RP2354)
uart_inst_t model_uart[2] = {{.unit = 0}, {.unit = 1}};
static void (*handlers[2])(void);
static int rx[512], rh, rc;
unsigned uart_init(uart_inst_t *u, unsigned b) {
  extern int model_uart_mux_ready(int);
  if (!model_uart_mux_ready(u->unit))return 0;
  if (model_uart_fault(1))
    return 0;
  u->enabled = 1;
  units++;
  txcount = 0;
  rh = rc = 0;
  return b;
}
void uart_deinit(uart_inst_t *u) {
  if (u->enabled)
    units--;
  u->enabled = 0;
  u->hw.fr = 0;
  rh = rc = 0;
}
bool uart_is_enabled(uart_inst_t *u) { return u->enabled != 0; }
bool uart_is_readable(uart_inst_t *u) {
  if (!rc)
    return false;
  u->hw.dr = (unsigned)rx[rh++ % 512];
  rc--;
  return true;
}
bool uart_is_writable(uart_inst_t *u) {
  (void)u;
  return !hold;
}
void uart_putc_raw(uart_inst_t *u, char b) {
  sent((uint8_t)b);
  u->hw.fr = 0;
}
unsigned uart_set_baudrate(uart_inst_t *u, unsigned b) {
  (void)u;
  return b;
}
void uart_set_format(uart_inst_t *u, unsigned b, unsigned s, int p) {
  (void)u;
  (void)b;
  (void)s;
  (void)p;
}
void uart_set_hw_flow(uart_inst_t *u, bool a, bool b) {
  (void)u;
  (void)a;
  (void)b;
}
void uart_set_translate_crlf(uart_inst_t *u, bool b) {
  (void)u;
  (void)b;
}
void uart_set_irq_enables(uart_inst_t *u, bool a, bool b) {
  (void)u;
  (void)a;
  (void)b;
}
void gpio_set_inover(unsigned p, int v) {
  (void)p;
  (void)v;
}
void gpio_set_outover(unsigned p, int v) {
  (void)p;
  (void)v;
}
void irq_add_shared_handler(unsigned n, void (*h)(void), unsigned p) {
  (void)p;
  handlers[n - UART0_IRQ] = h;
}
void irq_remove_handler(unsigned n, void (*h)(void)) {
  (void)h;
  handlers[n - UART0_IRQ] = 0;
}
void irq_set_enabled(unsigned n, bool e) {
  (void)n;
  (void)e;
}
void model_inject(int b, int e) {
  rx[(rh + rc) % 512] = b | (e & HEX_UART_PARITY ? UART_UARTDR_PE_BITS : 0) |
                        (e & HEX_UART_FRAME ? UART_UARTDR_FE_BITS : 0) |
                        (e & HEX_UART_OVERFLOW ? UART_UARTDR_OE_BITS : 0);
  rc++;
  if (handlers[0])
    handlers[0]();
}
void sleep_ms(unsigned n) { wait_tick(n); }
#else
static int installed[3], rx[512], rh, rc, event;
USART_TypeDef model_usart;
UART_HandleTypeDef model_handle = {.Instance = &model_usart};
static int pending;
int uart_param_config(int n, const uart_config_t *c) {
  (void)n;
  (void)c;
  return model_uart_fault(1) ? -1 : 0;
}
int uart_set_line_inverse(int n, unsigned c) {
  (void)n;
  (void)c;
  return 0;
}
static int recorded_pins[4];
int model_uart_pin(int index){return index>=0 && index<4?recorded_pins[index]:-99;}
int uart_set_pin(int n, int a, int b, int c, int d) {
  (void)n;
  recorded_pins[0]=a;recorded_pins[1]=b;recorded_pins[2]=c;recorded_pins[3]=d;
  return model_uart_fault(2) ? -1 : 0;
}
bool uart_is_driver_installed(int n) { return installed[n] != 0; }
int uart_driver_install(int n, int r, int t, int q, QueueHandle_t *h, int f) {
  (void)r;
  (void)t;
  (void)q;
  (void)f;
  if (model_uart_fault(3))
    return -1;
  installed[n] = 1;
  units++;
  *h = &installed[n];
  txcount = rh = rc = event = 0;
  return 0;
}
int uart_driver_delete(int n) {
  if (model_uart_fault(4))
    return -1;
  if (installed[n])
    units--;
  installed[n] = 0;
  rh = rc = event = 0;
  return 0;
}
int uart_flush_input(int n) {
  (void)n;
  rh = rc = 0;
  return ESP_OK;
}
int uart_read_bytes(int n, void *out, uint32_t cap, uint32_t ticks) {
  (void)n;
  (void)ticks;
  int copied = 0;
  while (rc && cap--) {
    ((uint8_t *)out)[copied++] = (uint8_t)rx[rh++ % 512];
    rc--;
  }
  return copied;
}
int uart_tx_chars(int n, const char *b, uint32_t c) {
  (void)n;
  if (hold)
    return 0;
  if (c > 7)
    c = 7;
  for (unsigned i = 0; i < c; i++)
    sent(b[i]);
  return (int)c;
}
int uart_wait_tx_done(int n, uint32_t t) {
  (void)n;
  (void)t;
  return hold ? ESP_ERR_TIMEOUT : ESP_OK;
}
int xQueueReceive(QueueHandle_t q, void *out, unsigned t) {
  (void)q;
  (void)t;
  if (!event)
    return 0;
  ((uart_event_t *)out)->type = event;
  event = 0;
  return 1;
}
void vTaskDelay(unsigned n) { wait_tick(n); }
HAL_StatusTypeDef HAL_UART_Init(UART_HandleTypeDef *h) {
  if (model_uart_fault(1))
    return HAL_ERROR;
  if (!h->installed) {
    h->installed = 1;
    units++;
    txcount = 0;
  }
  return HAL_OK;
}
HAL_StatusTypeDef HAL_UART_DeInit(UART_HandleTypeDef *h) {
  if (model_uart_fault(4))
    return HAL_ERROR;
  if (h->installed)
    units--;
  h->installed = 0;
  return HAL_OK;
}
HAL_StatusTypeDef HAL_UART_Abort(UART_HandleTypeDef *h) {
  if (model_uart_fault(5))
    return HAL_ERROR;
  h->rx = 0;
  pending = 0;
  return HAL_OK;
}
HAL_StatusTypeDef HAL_UART_AbortReceive(UART_HandleTypeDef *h) {
  h->rx = 0;
  return HAL_OK;
}
HAL_StatusTypeDef HAL_UART_Receive_IT(UART_HandleTypeDef *h, uint8_t *b,
                                      uint16_t n) {
  (void)n;
  if (model_uart_fault(3))
    return HAL_ERROR;
  h->error = 0; /* UART_Start_Receive_IT resets ErrorCode. */
  h->rx = b;
  h->RxState = HAL_UART_STATE_BUSY_RX;
  return HAL_OK;
}
uint32_t HAL_UART_GetError(UART_HandleTypeDef *h) { return h->error; }
int uart_flag(UART_HandleTypeDef *h, int f) {
  if (pending) {
    sent((int)h->Instance->DR);
    pending = 0;
  }
  if (f == UART_FLAG_TXE && !hold) {
    pending = 1;
    return 1;
  }
  return f == UART_FLAG_TC && !hold;
}
void HAL_Delay(unsigned n) { wait_tick(n); }
void model_inject(int b, int e) {
#if defined(NILFRAMEWORK_ESP32)
  if (e) {
    event = e & HEX_UART_PARITY     ? UART_PARITY_ERR
            : e & HEX_UART_OVERFLOW ? UART_FIFO_OVF
                                    : UART_FRAME_ERR;
    return;
  }
  rx[(rh + rc) % 512] = b;
  rc++;
#else
  UART_HandleTypeDef *h = &model_handle;
  if (!h->rx)
    return;
  *h->rx = (uint8_t)b;
  h->error = (e & HEX_UART_PARITY ? HAL_UART_ERROR_PE : 0) |
             (e & HEX_UART_FRAME ? HAL_UART_ERROR_FE : 0) |
             (e & HEX_UART_OVERFLOW ? HAL_UART_ERROR_ORE : 0);
  h->RxState = HAL_UART_STATE_READY;
  hex_stm32_uart_rx_complete(h);
  /* A non-blocking HAL error may follow RxCpltCallback after re-arming. */
  if(e)hex_stm32_uart_error(h);
  h->error = 0;
#endif
}
#endif
