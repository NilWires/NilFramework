#include "nilframework_nrf54.h"
#include <errno.h>
#include <string.h>
#include <zephyr/drivers/gpio.h>
#include <zephyr/drivers/i2c.h>
#include <zephyr/drivers/pinctrl.h>
#include <zephyr/drivers/spi.h>
#include <zephyr/kernel.h>
#include <zephyr/pm/device.h>
#if !defined(NILFRAMEWORK_NRF54L15)
#error Wrong platform selected
#endif
static const HnDevice *owners[64];
static unsigned references[64];
int hn_error(int e) {
  return !e                              ? 0
         : e == -ETIMEDOUT               ? HX_TIMEOUT
         : e == -EBUSY                   ? HX_BUSY
         : e == -ENOMEM                  ? HX_LIMIT
         : e == -ENOTSUP || e == -ENOSYS ? HX_UNSUPPORTED
         : e == -EINVAL                  ? HX_ARGUMENT
                                         : HX_IO;
}
uintptr_t hx_irq_lock(int isr) {
  (void)isr;
  return irq_lock();
}
void hx_irq_unlock(uintptr_t key, int isr) {
  (void)isr;
  irq_unlock((unsigned)key);
}
int hn_claim(const HnDevice *b) {
  if (!b || !b->device || b->hardware_id < 0 || b->hardware_id >= 64 ||
      !device_is_ready(b->device))
    return HX_ARGUMENT;
  uintptr_t key = hx_irq_lock(0);
  int id = b->hardware_id;
  if (owners[id] && owners[id] != b) {
    hx_irq_unlock(key, 0);
    return HX_BUSY;
  }
  if (references[id] == UINT32_MAX) {
    hx_irq_unlock(key, 0);
    return HX_LIMIT;
  }
  owners[id] = b;
  references[id]++;
  hx_irq_unlock(key, 0);
  if (references[id] == 1 && b->pins) {
    int e = pinctrl_apply_state(b->pins, PINCTRL_STATE_DEFAULT);
    if (e) {
      hn_release(b);
      return hn_error(e);
    }
  }
  return 0;
}
void hn_release(const HnDevice *b) {
  uintptr_t key = hx_irq_lock(0);
  if (b && b->hardware_id >= 0 && b->hardware_id < 64 &&
      owners[b->hardware_id] == b && references[b->hardware_id] &&
      !--references[b->hardware_id])
    owners[b->hardware_id] = NULL;
  hx_irq_unlock(key, 0);
}
const struct device *hn_gpio(const HxPortConfig *c, int pin) {
  if (!c || pin < 0 || pin >= 96)
    return NULL;
  const struct device *d = c->ports[pin / 32];
  if (!d || !device_is_ready(d))
    return NULL;
  const struct gpio_driver_config *g = d->config;
  return g && (g->port_pin_mask & (UINT32_C(1) << (pin % 32))) ? d : NULL;
}
int hx_gpio_supported(const HxPortConfig *c, int pin, int mode) {
  return hn_gpio(c, pin) && mode >= 0 && mode <= 5;
}
int hx_gpio_mode(const HxPortConfig *c, int pin, int mode) {
  const struct device *d = hn_gpio(c, pin);
  if (!d || mode < 0 || mode > 5)
    return HX_UNSUPPORTED;
  gpio_flags_t flags = mode < 3 ? GPIO_INPUT : GPIO_OUTPUT_LOW;
  if (mode == 1)
    flags |= GPIO_PULL_DOWN;
  if (mode == 2 || mode == 5)
    flags |= GPIO_PULL_UP;
  if (mode >= 4)
    flags |= GPIO_OPEN_DRAIN;
  return hn_error(gpio_pin_configure(d, pin % 32, flags));
}
int hx_gpio_read(const HxPortConfig *c, int pin) {
  const struct device *d = hn_gpio(c, pin);
  return d ? gpio_pin_get_raw(d, pin % 32) : HX_ARGUMENT;
}
int hx_gpio_write(const HxPortConfig *c, int pin, int value) {
  const struct device *d = hn_gpio(c, pin);
  return d ? hn_error(gpio_pin_set_raw(d, pin % 32, value)) : HX_ARGUMENT;
}
typedef struct {
  struct gpio_callback callback;
  int pin, installed;
} Irq;
static Irq interrupts[96];
static void edge(const struct device *port, struct gpio_callback *cb,
                 gpio_port_pins_t pins) {
  Irq *entry = CONTAINER_OF(cb, Irq, callback);
  uint32_t mask = UINT32_C(1) << (entry->pin % 32);
  if (entry->installed && (pins & mask)) {
    int value = gpio_pin_get_raw(port, entry->pin % 32);
    if (value >= 0)
      hex_port_gpio_edge(entry->pin, value != 0);
  }
}
int hx_gpio_irq(const HxPortConfig *c, int pin, int events, int mode) {
  (void)mode;
  const struct device *d = hn_gpio(c, pin);
  if (!d || events < 0 || events > 3)
    return HX_ARGUMENT;
  Irq *entry = &interrupts[pin];
  int added = 0;
  if (events && !entry->installed) {
    entry->pin = pin;
    gpio_init_callback(&entry->callback, edge, UINT32_C(1) << (pin % 32));
    int e = gpio_add_callback(d, &entry->callback);
    if (e)
      return hn_error(e);
    entry->installed = 1;
    added = 1;
  }
  gpio_flags_t flags = events == 3   ? GPIO_INT_EDGE_BOTH
                       : events == 1 ? GPIO_INT_EDGE_RISING
                       : events == 2 ? GPIO_INT_EDGE_FALLING
                                     : GPIO_INT_DISABLE;
  int e = gpio_pin_interrupt_configure(d, pin % 32, flags);
  if (e) {
    if (added && !gpio_remove_callback(d, &entry->callback))
      entry->installed = 0;
    return hn_error(e);
  }
  if (!events && entry->installed) {
    e = gpio_remove_callback(d, &entry->callback);
    if (e)
      return hn_error(e);
    entry->installed = 0;
  }
  return 0;
}
int hx_gpio_close(const HxPortConfig *c, int pin) {
  int e = hx_gpio_irq(c, pin, 0, 0);
  if (e)
    return e;
  const struct device *d = hn_gpio(c, pin);
  return d ? hn_error(gpio_pin_configure(d, pin % 32, GPIO_DISCONNECTED))
           : HX_ARGUMENT;
}
int64_t hex_clock_ticks(void) {
  return k_ticks_to_us_floor64(k_uptime_ticks()) * 10;
}
int32_t hex_delay_microseconds(int32_t us, int32_t yield) {
  if (us < 0 || k_is_in_isr() || (yield != 0 && yield != 1))
    return HX_ARGUMENT;
  if (yield && us >= 1000) {
    k_msleep(us / 1000);
    us %= 1000;
  }
  if (us)
    k_busy_wait((uint32_t)us);
  return 0;
}
int32_t hex_thread_sleep_ms(int32_t ms) {
  if (ms < 0 || k_is_in_isr())
    return HX_ARGUMENT;
  if (ms)
    k_msleep(ms);
  else
    k_yield();
  return 0;
}
typedef struct {
  int used, cs, active, poison;
  const HnSpi *binding;
  struct spi_config config;
  const HxPortConfig *port;
} Spi;
static Spi spi_slots[HX_DEVICES];
int hx_spi_info(const HxPortConfig *c, int bus, int field) {
  const HnSpi *b = c->spi[bus].instance;
  return b && field >= 0 && field <= 1 ? (field ? (int)b->max_hz : 125000)
                                       : HX_UNSUPPORTED;
}
int hx_spi_open(const HxPortConfig *c, int bus, int cs, int hz, int mode,
                int flow, int bits, int active, void **out) {
  const HnSpi *b = c->spi[bus].instance;
  if (!b || b->sck != c->spi[bus].sck || b->mosi != c->spi[bus].mosi ||
      b->miso != c->spi[bus].miso)
    return HX_ARGUMENT;
  if (bits != 8 || flow != 0 || hz < 125000 || (uint32_t)hz > b->max_hz)
    return HX_UNSUPPORTED;
  Spi *s = NULL;
  for (int i = 0; i < HX_DEVICES; i++)
    if (!spi_slots[i].used) {
      s = &spi_slots[i];
      break;
    }
  if (!s)
    return HX_LIMIT;
  int e = hn_claim(&b->ip);
  if (e)
    return e;
  e = pm_device_action_run(b->ip.device, PM_DEVICE_ACTION_RESUME);
  if (e && e != -EALREADY) {
    hn_release(&b->ip);
    return hn_error(e);
  }
  if (cs >= 0) {
    const struct device *d = hn_gpio(c, cs);
    if (!d) {
      hn_release(&b->ip);
      return HX_ARGUMENT;
    }
    e = gpio_pin_configure(d, cs % 32,
                           active ? GPIO_OUTPUT_LOW : GPIO_OUTPUT_HIGH);
    if (e) {
      hn_release(&b->ip);
      return hn_error(e);
    }
  }
  *s = (Spi){.used = 1,
             .cs = cs,
             .active = active,
             .binding = b,
             .port = c,
             .config = {.frequency = (uint32_t)hz,
                        .operation = SPI_OP_MODE_MASTER | SPI_WORD_SET(8) |
                                     (mode & 1 ? SPI_MODE_CPHA : 0) |
                                     (mode & 2 ? SPI_MODE_CPOL : 0)}};
  *out = s;
  return 0;
}
int hx_spi_close(const HxPortConfig *c, int bus, void *native, int last) {
  (void)bus;
  Spi *s = native;
  if (!s || !s->used)
    return HX_HANDLE;
  if (s->cs >= 0) {
    int inactive = gpio_pin_set_raw(hn_gpio(c, s->cs), s->cs % 32, !s->active);
    if (inactive)
      return HX_CLEANUP;
    int e =
        gpio_pin_configure(hn_gpio(c, s->cs), s->cs % 32, GPIO_DISCONNECTED);
    if (e)
      return hn_error(e);
  }
  if (last) {
    int e =
        pm_device_action_run(s->binding->ip.device, PM_DEVICE_ACTION_SUSPEND);
    if (e && e != -EALREADY)
      return HX_CLEANUP;
  }
  hn_release(&s->binding->ip);
  s->used = 0;
  return 0;
}
int hx_spi_transfer(const HxPortConfig *c, void *native, const void *w, void *r,
                    int count, int op, int bits) {
  (void)c;
  Spi *s = native;
  if (!s || !s->used)
    return HX_HANDLE;
  if (s->poison)
    return HX_CLEANUP;
  if (bits != 8 || count < 0 || count > 512)
    return HX_UNSUPPORTED;
  struct spi_buf tx = {.buf = (void *)w, .len = (size_t)count},
                 rx = {.buf = r, .len = (size_t)count};
  struct spi_buf_set t = {&tx, 1}, q = {&rx, 1};
  const struct device *port = s->cs >= 0 ? hn_gpio(s->port, s->cs) : NULL;
  if (port) {
    int e = gpio_pin_set_raw(port, s->cs % 32, s->active);
    if (e)
      return hn_error(e);
  }
  int e = spi_transceive(s->binding->ip.device, &s->config, op == 1 ? NULL : &t,
                         op == 0 ? NULL : &q);
  int release = port ? gpio_pin_set_raw(port, s->cs % 32, !s->active) : 0;
  if (release) {
    s->poison = 1;
    return HX_CLEANUP;
  }
  return hn_error(e);
}
typedef struct {
  int used, speed;
  const HnI2c *binding;
} I2c;
static I2c i2c_slots[HX_DEVICES];
int hx_i2c_open(const HxPortConfig *c, int bus, int address, int speed,
                void **out) {
  (void)address;
  const HnI2c *b = c->i2c[bus].instance;
  if (!b || b->sda != c->i2c[bus].sda || b->scl != c->i2c[bus].scl)
    return HX_ARGUMENT;
  if (speed < 0 || speed > 1)
    return HX_UNSUPPORTED;
  I2c *s = NULL;
  for (int i = 0; i < HX_DEVICES; i++)
    if (!i2c_slots[i].used) {
      s = &i2c_slots[i];
      break;
    }
  if (!s)
    return HX_LIMIT;
  int e = hn_claim(&b->ip);
  if (e)
    return e;
  e = pm_device_action_run(b->ip.device, PM_DEVICE_ACTION_RESUME);
  if (e && e != -EALREADY) {
    hn_release(&b->ip);
    return hn_error(e);
  }
  *s = (I2c){1, speed, b};
  *out = s;
  return 0;
}
int hx_i2c_close(const HxPortConfig *c, int bus, void *native, int last) {
  (void)c;
  (void)bus;
  I2c *s = native;
  if (!s || !s->used)
    return HX_HANDLE;
  if (last) {
    int e =
        pm_device_action_run(s->binding->ip.device, PM_DEVICE_ACTION_SUSPEND);
    if (e && e != -EALREADY)
      return HX_CLEANUP;
  }
  hn_release(&s->binding->ip);
  s->used = 0;
  return 0;
}
int hx_i2c_transfer(const HxPortConfig *c, void *native, int address,
                    const uint8_t *w, int wc, uint8_t *r, int rc, int op,
                    int *count) {
  (void)c;
  (void)op;
  I2c *s = native;
  *count = 0;
  if (!s || !s->used)
    return HX_HANDLE;
  int e = i2c_configure(
      s->binding->ip.device,
      I2C_MODE_CONTROLLER |
          I2C_SPEED_SET(s->speed ? I2C_SPEED_FAST : I2C_SPEED_STANDARD));
  if (e)
    return hn_error(e);
  struct i2c_msg messages[2];
  uint8_t n = 0;
  if (wc)
    messages[n++] = (struct i2c_msg){
        .buf = (uint8_t *)w,
        .len = (uint32_t)wc,
        .flags = rc ? I2C_MSG_WRITE : I2C_MSG_WRITE | I2C_MSG_STOP};
  if (rc)
    messages[n++] = (struct i2c_msg){.buf = r,
                                     .len = (uint32_t)rc,
                                     .flags = I2C_MSG_READ | I2C_MSG_STOP |
                                              (wc ? I2C_MSG_RESTART : 0)};
  if (!n)
    return 1;
  e = i2c_transfer(s->binding->ip.device, messages, n, (uint16_t)address);
  if (!e) {
    *count = wc + rc;
    return 1;
  }
  return e == -ETIMEDOUT
             ? 2
             : 0; /* Generic Zephyr EIO does not identify NACK vs bus fault. */
}
int hx_port_cleanup(void) {
  for (int i = 0; i < HX_DEVICES; i++)
    if (spi_slots[i].used || i2c_slots[i].used)
      return HX_BUSY;
  for (int i = 0; i < 64; i++)
    if (references[i])
      return HX_BUSY;
  return 0;
}
