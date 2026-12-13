#include "nilframework_platform.h"
#include "uart_internal.h"
#if !defined(NILFRAMEWORK_ESP32)
#error ESP32 UART backend selected for another platform
#endif
#include "driver/gpio.h"
#include "driver/uart.h"
#include "freertos/FreeRTOS.h"
#include "freertos/queue.h"
#include "freertos/task.h"
extern uintptr_t hx_irq_lock(int);
extern void hx_irq_unlock(uintptr_t, int);
uintptr_t hx_uart_lock(int isr) { return hx_irq_lock(isr); }
void hx_uart_unlock(uintptr_t saved, int isr) { hx_irq_unlock(saved, isr); }
static int error(esp_err_t e) {
  return e == ESP_OK ? 0 : e == ESP_ERR_TIMEOUT ? UX_TIMEOUT : UX_IO;
}
int hx_uart_route(const HexUartRoute *r) {
#if defined(CONFIG_ESP_CONSOLE_UART_NUM) &&                                    \
    (defined(CONFIG_ESP_CONSOLE_UART_DEFAULT) ||                               \
     defined(CONFIG_ESP_CONSOLE_UART_CUSTOM))
  if (r->unit == CONFIG_ESP_CONSOLE_UART_NUM)
    return UX_BUSY;
#endif
  return r->unit >= 0 && r->unit < SOC_UART_HP_NUM &&
                 GPIO_IS_VALID_OUTPUT_GPIO(r->tx) &&
                 GPIO_IS_VALID_GPIO(r->rx) &&
                 (r->rts < 0 || GPIO_IS_VALID_OUTPUT_GPIO(r->rts)) &&
                 (r->cts < 0 || GPIO_IS_VALID_GPIO(r->cts))
             ? 0
             : UX_ARGUMENT;
}
int hx_uart_same(const HexUartRoute *a, const HexUartRoute *b) {
  return a->unit == b->unit;
}
int hx_uart_validate(const HexUartRoute *r, const HexUartSettings *s) {
  (void)r;
  return s->baud >= 300 && s->baud <= 3000000 ? 0 : UX_UNSUPPORTED;
}
int hx_uart_configure(const HexUartRoute *r, HexUartState *s,
                      const HexUartSettings *c) {
  (void)s;
  uart_config_t cfg = {.baud_rate = c->baud,
                       .data_bits = (uart_word_length_t)(c->bits - 5),
                       .parity = c->parity == 1   ? UART_PARITY_ODD
                                 : c->parity == 2 ? UART_PARITY_EVEN
                                                  : UART_PARITY_DISABLE,
                       .stop_bits = c->stop == 1   ? UART_STOP_BITS_1
                                    : c->stop == 2 ? UART_STOP_BITS_2
                                                   : UART_STOP_BITS_1_5,
                       .flow_ctrl = c->handshake == 2
                                        ? UART_HW_FLOWCTRL_CTS_RTS
                                        : UART_HW_FLOWCTRL_DISABLE,
                       .rx_flow_ctrl_thresh = 32,
                       .source_clk = UART_SCLK_DEFAULT};
  int e = error(uart_param_config(r->unit, &cfg));
  if (e < 0)
    return e;
  return error(uart_set_line_inverse(
      r->unit, c->invert ? UART_SIGNAL_TXD_INV | UART_SIGNAL_RXD_INV : 0));
}
int hx_uart_open(const HexUartRoute *r, HexUartState *s,
                 const HexUartSettings *c) {
  if (uart_is_driver_installed(r->unit))
    return UX_BUSY;
  /* Install first: parameter configuration acquires SDK clock resources.
     An owned driver makes every subsequent failure unwind through delete. */
  s->configured = 1;
  QueueHandle_t queue = NULL;
  int e = error(uart_driver_install(r->unit, c->size < 256 ? 256 : c->size, 0,
                                    8, &queue, 0));
  if (e < 0)
    return e;
  s->installed = 1;
  s->queue = queue;
  e = hx_uart_configure(r, s, c);
  if (e < 0)
    return e;
  e = error(uart_set_pin(r->unit, r->tx, r->rx, r->rts, r->cts));
  if (e < 0)
    return e;
  return 0;
}
int hx_uart_close(const HexUartRoute *r, HexUartState *s) {
  s->closing = 1;
  if (s->installed) {
    int e = error(uart_driver_delete(r->unit));
    if (e < 0)
      return e;
    s->installed = 0;
    s->queue = NULL;
  }
  if (s->configured) {
    int pins[4] = {r->tx, r->rx, r->rts, r->cts};
    for (int i = 0; i < 4; i++)
      if (pins[i] >= 0) {
        int e = error(gpio_reset_pin(pins[i]));
        if (e < 0)
          return e;
      }
    s->configured = 0;
  }
  return 0;
}
void hx_uart_service(const HexUartRoute *r, HexUartState *s) {
  uart_event_t event;
  int discard = 0;
  for (int i = 0; i < 8 && xQueueReceive(s->queue, &event, 0); i++) {
    int errors = event.type == UART_FIFO_OVF || event.type == UART_BUFFER_FULL
                     ? HEX_UART_OVERFLOW
                 : event.type == UART_PARITY_ERR ? HEX_UART_PARITY
                 : event.type == UART_FRAME_ERR || event.type == UART_BREAK
                     ? HEX_UART_FRAME
                     : 0;
    if (errors) {
      hex_uart_rx_owner(s->token, 0, errors);
      discard = 1;
    }
  }
  /* IDF reports framing errors separately from RX bytes. Their byte position
     is unavailable, so discard pending SDK RX rather than return corrupt data.
   */
  if (discard) {
    if (uart_flush_input(r->unit) != ESP_OK)
      hex_uart_rx_owner(s->token, 0, HEX_UART_DRIVER);
    return;
  }
  uint8_t bytes[32];
  /* The profile caps RX at 1024 bytes. Drain one bounded snapshot so
     BytesToRead/ReadExisting see the pending driver buffer, not just one chunk.
   */
  for (int batch = 0; batch < 32; batch++) {
    int n = uart_read_bytes(r->unit, bytes, sizeof(bytes), 0);
    if (n < 0) {
      hex_uart_rx_owner(s->token, 0, HEX_UART_DRIVER);
      return;
    }
    if (!n)
      return;
    for (int i = 0; i < n; i++)
      hex_uart_rx_owner(s->token, bytes[i], 0);
  }
}
int hx_uart_write(const HexUartRoute *r, HexUartState *s, const uint8_t *data,
                  int n) {
  (void)s;
  return uart_tx_chars(r->unit, (const char *)data, (uint32_t)n);
}
int hx_uart_busy(const HexUartRoute *r, HexUartState *s) {
  (void)s;
  esp_err_t e = uart_wait_tx_done(r->unit, 0);
  return e == ESP_OK ? 0 : e == ESP_ERR_TIMEOUT ? 1 : UX_IO;
}
void hx_uart_wait(void) { vTaskDelay(1); }
