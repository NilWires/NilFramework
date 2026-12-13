#include "nilframework_nrf54.h"
#include "uart_internal.h"
#include <errno.h>
#include <string.h>
#include <zephyr/drivers/uart.h>
#include <zephyr/kernel.h>
#include <zephyr/pm/device.h>
typedef struct {
  const HnUart *binding;
  HexUartState *owner;
  uint8_t rx[2][256], tx[256];
  volatile unsigned held[2];
  volatile int receiving, transmitting;
} Uart;
static Uart slots[4];
uintptr_t hx_uart_lock(int isr) { return hx_irq_lock(isr); }
void hx_uart_unlock(uintptr_t key, int isr) { hx_irq_unlock(key, isr); }
int hx_uart_route(const HexUartRoute *r) {
  const HnUart *b = r->instance;
  return b && device_is_ready(b->ip.device) && r->tx == b->tx &&
                 r->rx == b->rx && r->rts < 0 && r->cts < 0
             ? 0
             : UX_ARGUMENT;
}
int hx_uart_same(const HexUartRoute *a, const HexUartRoute *b) {
  return ((HnUart *)a->instance)->ip.hardware_id ==
         ((HnUart *)b->instance)->ip.hardware_id;
}
int hx_uart_validate(const HexUartRoute *r, const HexUartSettings *s) {
  (void)r;
  return s->baud >= 1200 && s->baud <= 1000000 && s->bits == 8 &&
                 s->stop == 1 && s->parity == 0 && !s->handshake && !s->invert
             ? 0
             : UX_UNSUPPORTED;
}
static void event(const struct device *dev, struct uart_event *e, void *data) {
  Uart *s = data;
  HexUartState *owner = s->owner;
  if (!owner)
    return;
  switch (e->type) {
  case UART_RX_RDY:
    if (!owner->closing)
      for (size_t i = 0; i < e->data.rx.len; i++)
        hex_uart_rx(owner->token, e->data.rx.buf[e->data.rx.offset + i], 0);
    break;
  case UART_RX_BUF_REQUEST:
    if (!owner->closing)
      for (int i = 0; i < 2; i++)
        if (!s->held[i]) {
          s->held[i] = 1;
          int r = uart_rx_buf_rsp(dev, s->rx[i], sizeof(s->rx[i]));
          if (r) {
            s->held[i] = 0;
            hex_uart_rx(owner->token, 0, HEX_UART_DRIVER);
          }
          break;
        }
    break;
  case UART_RX_BUF_RELEASED:
    for (int i = 0; i < 2; i++)
      if (e->data.rx_buf.buf == s->rx[i])
        s->held[i] = 0;
    break;
  case UART_RX_DISABLED:
    s->receiving = 0;
    if (!owner->closing)
      hex_uart_rx(owner->token, 0, HEX_UART_DRIVER);
    break;
  case UART_RX_STOPPED:
    if (!owner->closing)
      hex_uart_rx(owner->token, 0, HEX_UART_DRIVER);
    break;
  case UART_TX_DONE:
    s->transmitting = 0;
    break;
  case UART_TX_ABORTED:
    s->transmitting = 0;
    if (!owner->closing)
      hex_uart_rx(owner->token, 0, HEX_UART_DRIVER);
    break;
  default:
    break;
  }
}
int hx_uart_configure(const HexUartRoute *r, HexUartState *s,
                      const HexUartSettings *c) {
  if (s->installed)
    return UX_UNSUPPORTED; /* Live reconfiguration needs a quiescent RX
                              generation. */
  const HnUart *b = r->instance;
  struct uart_config config = {.baudrate = c->baud,
                               .parity = UART_CFG_PARITY_NONE,
                               .stop_bits = UART_CFG_STOP_BITS_1,
                               .data_bits = UART_CFG_DATA_BITS_8,
                               .flow_ctrl = UART_CFG_FLOW_CTRL_NONE};
  return hn_error(uart_configure(b->ip.device, &config));
}
int hx_uart_open(const HexUartRoute *r, HexUartState *s,
                 const HexUartSettings *c) {
  Uart *slot = NULL;
  for (int i = 0; i < 4; i++)
    if (!slots[i].owner) {
      slot = &slots[i];
      break;
    }
  if (!slot)
    return UX_LIMIT;
  const HnUart *b = r->instance;
  int e = hn_claim(&b->ip);
  if (e)
    return e;
  memset(slot, 0, sizeof(*slot));
  slot->binding = b;
  slot->owner = s;
  s->queue = slot;
  s->configured = 1;
  e = pm_device_action_run(b->ip.device, PM_DEVICE_ACTION_RESUME);
  if (e && e != -EALREADY)
    return hn_error(e);
  e = hx_uart_configure(r, s, c);
  if (e)
    return e;
  e = uart_callback_set(b->ip.device, event, slot);
  if (e)
    return hn_error(e);
  s->installed = 1;
  s->closing = 0;
  slot->held[0] = 1;
  slot->receiving = 1;
  e = uart_rx_enable(b->ip.device, slot->rx[0], sizeof(slot->rx[0]), 1000);
  if (e) {
    slot->held[0] = 0;
    slot->receiving = 0;
  }
  return hn_error(e);
}
int hx_uart_write(const HexUartRoute *r, HexUartState *s, const uint8_t *data,
                  int bytes) {
  (void)r;
  Uart *slot = s->queue;
  if (!slot || s->closing)
    return UX_HANDLE;
  uintptr_t key = hx_irq_lock(0);
  if (slot->transmitting) {
    hx_irq_unlock(key, 0);
    return 0;
  }
  int n = bytes > 256 ? 256 : bytes;
  if (n <= 0) {
    hx_irq_unlock(key, 0);
    return 0;
  }
  memcpy(slot->tx, data, n);
  slot->transmitting = 1;
  hx_irq_unlock(key, 0);
  int e = uart_tx(slot->binding->ip.device, slot->tx, n, 1000000);
  if (e) {
    slot->transmitting = 0;
    return hn_error(e);
  }
  return n;
}
int hx_uart_busy(const HexUartRoute *r, HexUartState *s) {
  (void)r;
  Uart *slot = s->queue;
  return slot ? slot->transmitting : 0;
}
void hx_uart_service(const HexUartRoute *r, HexUartState *s) {
  (void)r;
  (void)s;
}
void hx_uart_wait(void) { k_msleep(1); }
int hx_uart_close(const HexUartRoute *r, HexUartState *s) {
  (void)r;
  Uart *slot = s->queue;
  if (!slot)
    return 0;
  s->closing = 1;
  const struct device *d = slot->binding->ip.device;
  if (slot->receiving) {
    int e = uart_rx_disable(d);
    if (e && e != -EFAULT)
      return UX_CLEANUP;
  }
  if (slot->transmitting) {
    int e = uart_tx_abort(d);
    if (e && e != -EFAULT)
      return UX_CLEANUP;
  }
  int64_t until = k_uptime_get() + 100;
  while (slot->receiving || slot->transmitting || slot->held[0] ||
         slot->held[1]) {
    if (k_uptime_get() >= until)
      return UX_CLEANUP;
    k_msleep(1);
  }
  /* Static callback storage stays valid even if an unexpected late event
   * arrives. */
  int power = pm_device_action_run(d, PM_DEVICE_ACTION_SUSPEND);
  if (power && power != -EALREADY)
    return UX_CLEANUP;
  slot->owner = NULL;
  hn_release(&slot->binding->ip);
  slot->binding = NULL;
  s->queue = NULL;
  s->installed = s->configured = 0;
  return 0;
}
