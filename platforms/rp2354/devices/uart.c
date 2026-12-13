#include "hardware/uart.h"
#include "hardware/clocks.h"
#include "hardware/gpio.h"
#include "hardware/irq.h"
#include "hardware/sync.h"
#include "nilframework_rp2354_devices.h"
#include "pico/time.h"
#include "uart_internal.h"
static HexUartState *units[2];
static uart_inst_t *instance(int unit) { return unit ? uart1 : uart0; }
static int mux(int p, int unit) {
  return p >= 0 && (unsigned)p < NUM_BANK0_GPIOS &&
         (((p >> 2) ^ (p >> 3)) & 1) == unit;
}
int hx_uart_route(const HexUartRoute *r) {
  return r->unit >= 0 && r->unit < 2 && mux(r->tx, r->unit) &&
                 mux(r->rx, r->unit) && !(r->tx & 1) && (r->rx & 1) &&
                 (r->rts < 0 || (mux(r->rts, r->unit) && (r->rts & 3) == 3)) &&
                 (r->cts < 0 || (mux(r->cts, r->unit) && (r->cts & 3) == 2))
             ? 0
             : UX_ARGUMENT;
}
int hx_uart_same(const HexUartRoute *a, const HexUartRoute *b) {
  return a->unit == b->unit;
}
int hx_uart_validate(const HexUartRoute *r, const HexUartSettings *s) {
  (void)r;
  return s->baud >= 300 && s->baud <= 3000000 && s->stop != 3 &&
                 !(s->bits == 5 && s->stop == 2)
             ? 0
             : UX_UNSUPPORTED;
}
uintptr_t hx_uart_lock(int isr) {
  (void)isr;
  return save_and_disable_interrupts();
}
void hx_uart_unlock(uintptr_t saved, int isr) {
  (void)isr;
  restore_interrupts((uint32_t)saved);
}
static void receive(int unit) {
  HexUartState *s = units[unit];
  uart_inst_t *u = instance(unit);
  if (!s || s->closing)
    return;
  for (int i = 0; i < 32 && uart_is_readable(u); i++) {
    uint32_t dr = uart_get_hw(u)->dr;
    int e =
        (dr & UART_UARTDR_OE_BITS ? HEX_UART_OVERFLOW : 0) |
        (dr & UART_UARTDR_PE_BITS ? HEX_UART_PARITY : 0) |
        (dr & (UART_UARTDR_FE_BITS | UART_UARTDR_BE_BITS) ? HEX_UART_FRAME : 0);
    hex_uart_rx(s->token, (int)(dr & 255), e);
  }
}
static void irq0(void) { receive(0); }
static void irq1(void) { receive(1); }
int hx_uart_configure(const HexUartRoute *r, HexUartState *s,
                      const HexUartSettings *c) {
  (void)s;
  uart_inst_t *u = instance(r->unit);
  uart_set_baudrate(u, (unsigned)c->baud);
  uart_set_format(u, (unsigned)c->bits, (unsigned)c->stop,
                  c->parity == 1   ? UART_PARITY_ODD
                  : c->parity == 2 ? UART_PARITY_EVEN
                                   : UART_PARITY_NONE);
  uart_set_hw_flow(u, c->handshake == 2, c->handshake == 2);
  gpio_set_inover((unsigned)r->rx,
                  c->invert ? GPIO_OVERRIDE_INVERT : GPIO_OVERRIDE_NORMAL);
  gpio_set_outover((unsigned)r->tx,
                   c->invert ? GPIO_OVERRIDE_INVERT : GPIO_OVERRIDE_NORMAL);
  return 0;
}
int hx_uart_open(const HexUartRoute *r, HexUartState *s,
                 const HexUartSettings *c) {
  uart_inst_t *u = instance(r->unit);
  if (units[r->unit] || uart_is_enabled(u))
    return UX_BUSY;
  s->configured =
      1; /* uart_init may touch hardware before reporting failure. */
  /* Select the real RX input before uart_init enables the receiver. Otherwise
     the disconnected peripheral input can look like a low start/break and
     enqueue a spurious framing-error byte before Open has returned. Pins are
     already claimed and configured=1 ensures failure cleanup restores them. */
  gpio_set_function((unsigned)r->tx, UART_FUNCSEL_NUM(u, r->tx));
  gpio_set_function((unsigned)r->rx, UART_FUNCSEL_NUM(u, r->rx));
  if (!uart_init(u, (unsigned)c->baud))
    return UX_IO;
  uart_set_translate_crlf(u, false);
  hx_uart_configure(r, s, c);
  if (r->rts >= 0)
    gpio_set_function((unsigned)r->rts, GPIO_FUNC_UART);
  if (r->cts >= 0)
    gpio_set_function((unsigned)r->cts, GPIO_FUNC_UART);
  units[r->unit] = s;
  unsigned irq = r->unit ? UART1_IRQ : UART0_IRQ;
  irq_add_shared_handler(irq, r->unit ? irq1 : irq0,
                         PICO_SHARED_IRQ_HANDLER_DEFAULT_ORDER_PRIORITY);
  s->installed = 1;
  uart_set_irq_enables(u, true, false);
  irq_set_enabled(irq, true);
  return 0;
}
int hx_uart_close(const HexUartRoute *r, HexUartState *s) {
  if (!s->configured)
    return 0;
  s->closing = 1;
  uart_inst_t *u = instance(r->unit);
  unsigned irq = r->unit ? UART1_IRQ : UART0_IRQ;
  uart_set_irq_enables(u, false, false);
  if (s->installed) {
    irq_set_enabled(irq, false);
    irq_remove_handler(irq, r->unit ? irq1 : irq0);
    s->installed = 0;
  }
  units[r->unit] = NULL;
  uart_deinit(u);
  gpio_set_inover((unsigned)r->rx, GPIO_OVERRIDE_NORMAL);
  gpio_set_outover((unsigned)r->tx, GPIO_OVERRIDE_NORMAL);
  int pins[4] = {r->tx, r->rx, r->rts, r->cts};
  for (int i = 0; i < 4; i++)
    if (pins[i] >= 0)
      gpio_deinit((unsigned)pins[i]);
  s->configured = 0;
  return 0;
}
int hx_uart_write(const HexUartRoute *r, HexUartState *s, const uint8_t *data,
                  int n) {
  (void)s;
  uart_inst_t *u = instance(r->unit);
  int sent = 0;
  while (sent < n && uart_is_writable(u))
    uart_putc_raw(u, (char)data[sent++]);
  return sent;
}
int hx_uart_busy(const HexUartRoute *r, HexUartState *s) {
  (void)s;
  return (uart_get_hw(instance(r->unit))->fr & UART_UARTFR_BUSY_BITS) != 0;
}
void hx_uart_service(const HexUartRoute *r, HexUartState *s) {
  (void)r;
  (void)s; /* ISR owns RX FIFO; owner must not race it. */
}
void hx_uart_wait(void) { sleep_ms(1); }
