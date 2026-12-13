#include "sdk.h"
#include <errno.h>
#include <string.h>
static const struct gpio_driver_config masks[3] = {{31}, {65535}, {2047}};
struct device sdk_gpio[3] = {{&masks[0], 0}, {&masks[1], 1}, {&masks[2], 2}},
              sdk_spi = {0, 22}, sdk_i2c = {0, 21}, sdk_uart = {0, 30},
              sdk_adc = {0, 40}, sdk_pwm = {0, 41};
int sdk_fail, sdk_adc_hold, sdk_uart_hold, sdk_work_hold, sdk_stop_count;
static int result(void) {
  int e = sdk_fail;
  sdk_fail = 0;
  return e;
}
int pinctrl_apply_state(const struct pinctrl_dev_config *pins, uint8_t state) {
  (void)pins;
  (void)state;
  return result();
}
int pm_device_action_run(const struct device *dev, int action) {
  (void)dev;
  (void)action;
  return result();
}
static int levels[96];
static struct gpio_callback *callbacks[96];
int gpio_pin_configure(const struct device *d, int pin, gpio_flags_t flags) {
  int e = result();
  if (!e) {
    if (flags & GPIO_OUTPUT_HIGH)
      levels[d->id * 32 + pin] = 1;
    if (flags & GPIO_OUTPUT_LOW)
      levels[d->id * 32 + pin] = 0;
  }
  return e;
}
int gpio_pin_get_raw(const struct device *d, int pin) {
  int e = result();
  return e ? e : levels[d->id * 32 + pin];
}
int gpio_pin_set_raw(const struct device *d, int pin, int value) {
  int e = result();
  if (e)
    return e;
  levels[d->id * 32 + pin] = value;
  struct gpio_callback *cb = callbacks[d->id * 32 + pin];
  if (cb)
    cb->handler(d, cb, 1u << pin);
  return 0;
}
void gpio_init_callback(struct gpio_callback *c,
                        void (*f)(const struct device *, struct gpio_callback *,
                                  gpio_port_pins_t),
                        gpio_port_pins_t mask) {
  c->handler = f;
  c->mask = mask;
}
int gpio_add_callback(const struct device *d, struct gpio_callback *cb) {
  int e = result();
  if (e)
    return e;
  for (int i = 0; i < 32; i++)
    if (cb->mask & (1u << i))
      callbacks[d->id * 32 + i] = cb;
  return 0;
}
int gpio_remove_callback(const struct device *d, struct gpio_callback *cb) {
  int e = result();
  if (e)
    return e;
  for (int i = 0; i < 32; i++)
    if (callbacks[d->id * 32 + i] == cb)
      callbacks[d->id * 32 + i] = 0;
  return 0;
}
int gpio_pin_interrupt_configure(const struct device *d, int pin,
                                 gpio_flags_t flags) {
  (void)d;
  (void)pin;
  (void)flags;
  return result();
}
int spi_transceive(const struct device *d, const struct spi_config *c,
                   const struct spi_buf_set *w, const struct spi_buf_set *r) {
  (void)d;
  (void)c;
  int e = result();
  if (e)
    return e;
  if (r)
    for (size_t i = 0; i < r->buffers[0].len; i++)
      ((uint8_t *)r->buffers[0].buf)[i] =
          w ? ((uint8_t *)w->buffers[0].buf)[i] : 0xff;
  return 0;
}
int i2c_configure(const struct device *d, uint32_t c) {
  (void)d;
  (void)c;
  return result();
}
int i2c_transfer(const struct device *d, struct i2c_msg *m, uint8_t n,
                 uint16_t address) {
  (void)d;
  (void)address;
  int e = result();
  if (e)
    return e;
  if (n == 2 &&
      ((m[0].flags & I2C_MSG_STOP) || !(m[1].flags & I2C_MSG_RESTART)))
    return -EINVAL;
  for (int k = 0; k < n; k++)
    if (m[k].flags & I2C_MSG_READ)
      for (uint32_t i = 0; i < m[k].len; i++)
        m[k].buf[i] = 0x40 + i;
  sdk_stop_count++;
  return 0;
}
static int64_t now;
static struct k_work *works[4];
unsigned irq_lock(void) { return 0; }
void irq_unlock(unsigned key) { (void)key; }
int k_is_in_isr(void) { return 0; }
int64_t k_uptime_ticks(void) { return now; }
int64_t k_uptime_get(void) { return now; }
void sdk_pump(void) {
  for (int i = 0; i < 4; i++)
    if (works[i]) {
      struct k_work *w = works[i];
      if (w->busy == 1) {
        w->busy = 2;
        w->handler(w);
      }
      if (!sdk_work_hold) {
        w->busy = 0;
        works[i] = 0;
      }
    }
}
void k_msleep(int ms) {
  now += ms;
  sdk_pump();
}
void k_busy_wait(uint32_t us) { now += us / 1000; }
void k_yield(void) { sdk_pump(); }
void k_work_queue_start(struct k_work_q *q, void *s, size_t z, int p, void *c) {
  (void)q;
  (void)s;
  (void)z;
  (void)p;
  (void)c;
}
void k_work_init(struct k_work *w, void (*f)(struct k_work *)) {
  w->handler = f;
  w->busy = 0;
}
int k_work_submit_to_queue(struct k_work_q *q, struct k_work *w) {
  (void)q;
  int e = result();
  if (e)
    return e;
  for (int i = 0; i < 4; i++)
    if (!works[i]) {
      works[i] = w;
      w->busy = 1;
      return 1;
    }
  return -ENOMEM;
}
int k_work_busy_get(struct k_work *w) { return w->busy; }
void k_poll_signal_init(struct k_poll_signal *s) {
  s->signaled = 0;
  s->result = 0;
}
void k_poll_signal_check(struct k_poll_signal *s, unsigned *set, int *r) {
  *set = s->signaled;
  *r = s->result;
}
int k_poll(struct k_poll_event *e, int n, int timeout) {
  (void)n;
  if (e->signal->signaled)
    return 0;
  k_msleep(timeout);
  return -ETIMEDOUT;
}
static const struct adc_sequence *adc_sequence;
static struct k_poll_signal *adc_signal;
int adc_channel_setup(const struct device *d, const struct adc_channel_cfg *c) {
  (void)d;
  return c->channel_id == 5 && c->input_positive == 6 ? result() : -EINVAL;
}
void sdk_complete_adc(void) {
  if (adc_signal) {
    *(int16_t *)adc_sequence->buffer = 2048;
    adc_signal->result = 0;
    adc_signal->signaled = 1;
    adc_signal = 0;
  }
}
int adc_read_async(const struct device *d, const struct adc_sequence *s,
                   struct k_poll_signal *signal) {
  (void)d;
  int e = result();
  if (e)
    return e;
  adc_sequence = s;
  adc_signal = signal;
  if (!sdk_adc_hold)
    sdk_complete_adc();
  return 0;
}
int pwm_get_cycles_per_sec(const struct device *d, uint32_t channel,
                           uint64_t *rate) {
  (void)d;
  (void)channel;
  *rate = 16000000;
  return result();
}
int pwm_set_cycles(const struct device *d, uint32_t channel, uint32_t period,
                   uint32_t pulse, uint32_t flags) {
  (void)d;
  (void)channel;
  (void)flags;
  if (!period || pulse > period)
    return -EINVAL;
  return result();
}
static uart_callback_t uart_handler;
static void *uart_data;
static uint8_t *rx[2];
static size_t rx_size;
static void uart_emit(const struct device *d, int type, uint8_t *buffer,
                      size_t count) {
  struct uart_event e = {.type = type};
  e.data.rx.buf = buffer;
  e.data.rx.offset = 0;
  e.data.rx.len = count;
  uart_handler(d, &e, uart_data);
}
int uart_configure(const struct device *d, const struct uart_config *c) {
  (void)d;
  (void)c;
  return result();
}
int uart_callback_set(const struct device *d, uart_callback_t cb, void *data) {
  (void)d;
  int e = result();
  if (!e) {
    uart_handler = cb;
    uart_data = data;
  }
  return e;
}
int uart_rx_enable(const struct device *d, uint8_t *buf, size_t size,
                   int32_t timeout) {
  (void)timeout;
  int e = result();
  if (e)
    return e;
  rx[0] = buf;
  rx_size = size;
  uart_emit(d, UART_RX_BUF_REQUEST, 0, 0);
  return 0;
}
int uart_rx_buf_rsp(const struct device *d, uint8_t *buf, size_t size) {
  (void)d;
  (void)size;
  rx[1] = buf;
  return result();
}
int uart_rx_disable(const struct device *d) {
  if (sdk_uart_hold)
    return 0;
  for (int i = 0; i < 2; i++)
    if (rx[i]) {
      uart_emit(d, UART_RX_BUF_RELEASED, rx[i], 0);
      rx[i] = 0;
    }
  uart_emit(d, UART_RX_DISABLED, 0, 0);
  return 0;
}
int uart_tx(const struct device *d, const uint8_t *data, size_t size,
            int32_t timeout) {
  (void)timeout;
  int e = result();
  if (e)
    return e;
  if (!rx[0] || size > rx_size)
    return -EIO;
  memcpy(rx[0], data, size);
  uart_emit(d, UART_RX_RDY, rx[0], size);
  uart_emit(d, UART_TX_DONE, 0, 0);
  return 0;
}
int uart_tx_abort(const struct device *d) {
  uart_emit(d, UART_TX_ABORTED, 0, 0);
  return 0;
}
