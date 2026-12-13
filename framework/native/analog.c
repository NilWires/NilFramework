#include "analog_internal.h"
#include <limits.h>
enum { ROUTES = 32, SLOTS = 16 };
static HexAdcRoute adcs[ROUTES];
static HexPwmRoute pwms[ROUTES];
static int adc_count, pwm_count, epoch, serial;
static uint32_t timeout_ms;
#if defined(NILFRAMEWORK_ESP32)
static int32_t analog_function(int32_t, int32_t, int32_t);
extern int hex_devices_install_analog_router(int32_t (*)(int32_t, int32_t,
                                                         int32_t));
#endif
typedef struct {
  int token, route, quarantine, poison;
  HexAnalogState sdk;
} Adc;
typedef struct {
  int token, route, quarantine, poison, frequency, actual, duty, running;
  HexAnalogState sdk;
} Pwm;
static Adc inputs[SLOTS];
static Pwm outputs[SLOTS];
static int ready(void) {
  int e = hex_devices_epoch();
  return e < 0 ? e : !epoch || e != epoch ? AX_HANDLE : 0;
}
static int live(void) {
  for (int i = 0; i < SLOTS; i++)
    if (inputs[i].token || inputs[i].quarantine || outputs[i].token ||
        outputs[i].quarantine)
      return 1;
  return 0;
}
static int others(int slot, int running) {
  for (int i = 0; i < SLOTS; i++)
    if (i != slot && (outputs[i].token || outputs[i].quarantine) &&
        hx_pwm_same_timer(&pwms[outputs[i].route],
                          &pwms[outputs[slot].route]) &&
        (!running || outputs[i].running))
      return 1;
  return 0;
}
int hex_analog_init(const HexAnalogConfig *c) {
  int current = hex_devices_epoch();
  if (current < 0)
    return current;
  if (live())
    return AX_BUSY;
  if (!c || c->version != 1 || c->adc_count < 0 || c->adc_count > ROUTES ||
      c->pwm_count < 0 || c->pwm_count > ROUTES || (!c->adc && c->adc_count) ||
      (!c->pwm && c->pwm_count) || !c->timeout_ms || c->timeout_ms > 60000)
    return AX_ARGUMENT;
  for (int i = 0; i < c->adc_count; i++) {
    const HexAdcRoute *a = &c->adc[i];
    if (a->unit < 0 || hex_devices_pin_allowed(a->pin) != 1 ||
        hx_adc_validate(a) < 0)
      return AX_ARGUMENT;
    for (int j = 0; j < i; j++)
      if (c->adc[j].pin == a->pin ||
          (hx_adc_same_unit(&c->adc[j], a) &&
           c->adc[j].instance != a->instance) ||
          (hx_adc_same_unit(&c->adc[j], a) && c->adc[j].channel == a->channel))
        return AX_ARGUMENT;
  }
  for (int i = 0; i < c->pwm_count; i++) {
    const HexPwmRoute *a = &c->pwm[i];
    if (a->chip < 0 || a->channel < 0 || hex_devices_pin_allowed(a->pin) != 1 ||
        hx_pwm_validate(a) < 0)
      return AX_ARGUMENT;
    for (int j = 0; j < i; j++) {
      if (hx_pwm_same_timer(&c->pwm[j], a) && c->pwm[j].instance != a->instance)
        return AX_ARGUMENT;
      if (hx_pwm_same_timer(&c->pwm[j], a) && c->pwm[j].clock_hz != a->clock_hz)
        return AX_ARGUMENT;
      if (c->pwm[j].pin == a->pin ||
          (c->pwm[j].chip == a->chip && c->pwm[j].channel == a->channel))
        return AX_ARGUMENT;
    }
  }
  for (int i = 0; i < c->adc_count; i++)
    adcs[i] = c->adc[i];
  for (int i = 0; i < c->pwm_count; i++)
    pwms[i] = c->pwm[i];
  adc_count = c->adc_count;
  pwm_count = c->pwm_count;
  timeout_ms = c->timeout_ms;
  epoch = current;
#if defined(NILFRAMEWORK_ESP32)
  return hex_devices_install_analog_router(analog_function);
#else
  return 0;
#endif
}
int hex_analog_recover(void) {
  int e = ready();
  if (e < 0)
    return e;
  for (int i = 0; i < SLOTS; i++) {
    if (inputs[i].quarantine) {
      e = hx_adc_close(&adcs[inputs[i].route], &inputs[i].sdk);
      if (e < 0)
        return e;
      hex_devices_release_analog(adcs[inputs[i].route].pin);
      inputs[i] = (Adc){0};
    }
    if (outputs[i].quarantine) {
      e = hx_pwm_close(&pwms[outputs[i].route], &outputs[i].sdk, others(i, 1));
      if (e < 0)
        return e;
      hex_devices_release_analog(pwms[outputs[i].route].pin);
      outputs[i] = (Pwm){0};
    }
  }
  return 0;
}
int hex_analog_deinit(void) {
  int e = hex_analog_recover();
  if (e < 0)
    return e;
  if (live())
    return AX_BUSY;
  epoch = adc_count = pwm_count = 0;
  return 0;
}
#if defined(NILFRAMEWORK_ESP32)
static int32_t analog_function(int32_t function, int32_t pin, int32_t write) {
  int e = ready();
  if (e < 0)
    return e;
  int kind = (unsigned)function >> 16,
      index = (((unsigned)function >> 8) & 255) - 1, signal = function & 255;
  int route = -1;
  if (kind == 5 && index == 0 && signal < adc_count)
    route = signal;
  if (kind == 4 && signal == 0 && index >= 0 && index < 16)
    for (int i = 0; i < pwm_count; i++)
      if (pwms[i].chip == 0 && pwms[i].channel == index)
        route = i;
  if (route < 0)
    return AX_UNSUPPORTED;
  if (!write)
    return kind == 5 ? adcs[route].pin : pwms[route].pin;
  if (write != 1 || hex_devices_pin_allowed(pin) != 1)
    return AX_ARGUMENT;
  if (live())
    return AX_BUSY;
  e = hex_devices_pin_busy(pin);
  if (e < 0)
    return e;
  if (e)
    return AX_BUSY;
  if (kind == 5) {
    HexAdcRoute next = adcs[route];
    next.pin = pin;
    if (hx_adc_validate(&next) < 0)
      return AX_ARGUMENT;
    for (int i = 0; i < adc_count; i++)
      if (i != route && adcs[i].pin == pin)
        return AX_BUSY;
    adcs[route] = next;
  } else {
    HexPwmRoute next = pwms[route];
    next.pin = pin;
    if (hx_pwm_validate(&next) < 0)
      return AX_ARGUMENT;
    for (int i = 0; i < pwm_count; i++)
      if (i != route && pwms[i].pin == pin)
        return AX_BUSY;
    pwms[route] = next;
  }
  return 0;
}
#endif
int32_t hex_adc_info(int32_t field) {
  int e = ready();
  if (e < 0)
    return e;
  return field == 0 ? adc_count : field == 1 ? 12 : AX_ARGUMENT;
}
int32_t hex_adc_open(int32_t channel) {
  int e = ready();
  if (e < 0)
    return e;
  if (channel < 0 || channel >= adc_count)
    return AX_ARGUMENT;
  if (serial == INT_MAX)
    return AX_LIMIT;
  int slot = -1;
  for (int i = 0; i < SLOTS; i++) {
    if ((inputs[i].quarantine || inputs[i].poison) &&
        hx_adc_same_unit(&adcs[inputs[i].route], &adcs[channel]))
      return AX_BUSY;
    if ((inputs[i].token || inputs[i].quarantine) && inputs[i].route == channel)
      return AX_BUSY;
    if (slot < 0 && !inputs[i].token && !inputs[i].quarantine)
      slot = i;
  }
  if (slot < 0)
    return AX_LIMIT;
  e = hex_devices_claim_analog(adcs[channel].pin);
  if (e < 0)
    return e;
  Adc *a = &inputs[slot];
  *a = (Adc){.route = channel};
  e = hx_adc_open(&adcs[channel], &a->sdk);
  if (e < 0) {
    if (hx_adc_close(&adcs[channel], &a->sdk) < 0) {
      a->quarantine = 1;
      return AX_CLEANUP;
    }
    hex_devices_release_analog(adcs[channel].pin);
    *a = (Adc){0};
    return e;
  }
  return a->token = ++serial;
}
int32_t hex_adc_read(int32_t token) {
  int e = ready();
  if (e < 0)
    return e;
  for (int i = 0; i < SLOTS; i++)
    if (token > 0 && inputs[i].token == token) {
      for (int j = 0; j < SLOTS; j++)
        if ((inputs[j].quarantine || inputs[j].poison) &&
            hx_adc_same_unit(&adcs[inputs[i].route], &adcs[inputs[j].route]))
          return AX_BUSY;
      e = hx_adc_read(&adcs[inputs[i].route], &inputs[i].sdk, timeout_ms);
      if (e == AX_CLEANUP)
        inputs[i].poison = 1;
      return e > 4095 ? AX_IO : e;
    }
  return AX_HANDLE;
}
int32_t hex_adc_close(int32_t token) {
  int e = ready();
  if (e < 0)
    return e;
  for (int i = 0; i < SLOTS; i++)
    if (token > 0 && inputs[i].token == token) {
      e = hx_adc_close(&adcs[inputs[i].route], &inputs[i].sdk);
      if (e < 0)
        return e;
      hex_devices_release_analog(adcs[inputs[i].route].pin);
      inputs[i] = (Adc){0};
      return 0;
    }
  return AX_HANDLE;
}
static int find_pwm(int token) {
  for (int i = 0; i < SLOTS; i++)
    if (token > 0 && outputs[i].token == token)
      return i;
  return -1;
}
static int controller_route(int chip) {
  int first = -1;
  for (int i = 0; i < pwm_count; i++)
    if (pwms[i].chip == chip) {
      if (first < 0)
        first = i;
      else if (!hx_pwm_same_timer(&pwms[first], &pwms[i]))
        return AX_UNSUPPORTED;
    }
  return first < 0 ? -13 : first;
}
int32_t hex_pwm_controller_info(int32_t index, int32_t field) {
  int e = ready();
  if (e < 0)
    return e;
  if (index < 0 || field < 0 || field > 1)
    return AX_ARGUMENT;
  for (int i = 0; i < pwm_count; i++) {
    int seen = 0;
    for (int j = 0; j < i; j++)
      if (pwms[j].chip == pwms[i].chip)
        seen = 1;
    if (seen)
      continue;
    if (index-- != 0)
      continue;
    e = controller_route(pwms[i].chip);
    if (e < 0)
      return e;
    if (!field)
      return pwms[i].chip;
    int count = 0;
    for (int j = 0; j < pwm_count; j++)
      if (pwms[j].chip == pwms[i].chip)
        count++;
    return count;
  }
  return -13;
}
int32_t hex_pwm_controller_prepare(int32_t chip, int32_t frequency) {
  int e = ready();
  if (e < 0)
    return e;
  if (chip < 0 || frequency < 1)
    return AX_ARGUMENT;
  int route = controller_route(chip);
  if (route < 0)
    return route;
  int actual = 0;
  for (int i = 0; i < SLOTS; i++)
    if ((outputs[i].token || outputs[i].quarantine) &&
        hx_pwm_same_timer(&pwms[route], &pwms[outputs[i].route])) {
      if (outputs[i].quarantine || outputs[i].poison)
        return AX_CLEANUP;
      if (outputs[i].frequency != frequency && outputs[i].actual != frequency)
        return AX_BUSY;
      if (actual && actual != outputs[i].actual)
        return AX_IO;
      actual = outputs[i].actual;
    }
  return actual ? actual : hx_pwm_prepare(&pwms[route], frequency);
}
int32_t hex_pwm_controller_open(int32_t chip, int32_t pin, int32_t frequency,
                                int32_t duty, int32_t *actual) {
  if (!actual)
    return AX_ARGUMENT;
  *actual = 0;
  int e = ready();
  if (e < 0)
    return e;
  if (chip < 0 || pin < 0)
    return AX_ARGUMENT;
  for (int i = 0; i < pwm_count; i++)
    if (pwms[i].chip == chip && pwms[i].pin == pin)
      return hex_pwm_open(chip, pwms[i].channel, -1, frequency, duty, actual);
  return AX_ARGUMENT;
}
int32_t hex_pwm_open(int32_t chip, int32_t channel, int32_t pin,
                     int32_t frequency, int32_t duty, int32_t *actual) {
  if (!actual)
    return AX_ARGUMENT;
  *actual = 0;
  int e = ready();
  if (e < 0)
    return e;
  if (frequency <= 0 || duty < 0 || duty > 10000 || serial == INT_MAX)
    return AX_ARGUMENT;
  int route = -1;
  for (int i = 0; i < pwm_count; i++)
    if (pin >= 0 ? pwms[i].pin == pin
                 : pwms[i].chip == chip && pwms[i].channel == channel) {
      route = i;
      break;
    }
  if (route < 0)
    return AX_ARGUMENT;
  int slot = -1, first = 1;
  for (int i = 0; i < SLOTS; i++) {
    if (outputs[i].token || outputs[i].quarantine) {
      const HexPwmRoute *other = &pwms[outputs[i].route];
      if (hx_pwm_same_output(other, &pwms[route]))
        return AX_BUSY;
      if (hx_pwm_same_timer(other, &pwms[route])) {
        if (outputs[i].quarantine || outputs[i].poison ||
            outputs[i].frequency != frequency)
          return AX_BUSY;
        first = 0;
      }
    } else if (slot < 0)
      slot = i;
  }
  if (slot < 0)
    return AX_LIMIT;
  e = hex_devices_claim_analog(pwms[route].pin);
  if (e < 0)
    return e;
  Pwm *a = &outputs[slot];
  *a = (Pwm){.route = route, .frequency = frequency, .duty = duty};
  e = hx_pwm_open(&pwms[route], &a->sdk, frequency, duty, first);
  if (e <= 0) {
    int error = e < 0 ? e : AX_IO;
    if (hx_pwm_close(&pwms[route], &a->sdk, others(slot, 1)) < 0) {
      a->quarantine = 1;
      return AX_CLEANUP;
    }
    hex_devices_release_analog(pwms[route].pin);
    *a = (Pwm){0};
    return error;
  }
  *actual = a->actual = e;
  return a->token = ++serial;
}
static int unsafe_timer(int slot) {
  for (int i = 0; i < SLOTS; i++)
    if ((outputs[i].poison || outputs[i].quarantine) &&
        hx_pwm_same_timer(&pwms[outputs[i].route], &pwms[outputs[slot].route]))
      return 1;
  return 0;
}
int32_t hex_pwm_frequency(int32_t token, int32_t frequency) {
  int e = ready();
  if (e < 0)
    return e;
  int i = find_pwm(token);
  if (i < 0)
    return AX_HANDLE;
  if (frequency <= 0)
    return AX_ARGUMENT;
  if (unsafe_timer(i))
    return AX_CLEANUP;
  Pwm *p = &outputs[i];
  if (others(i, 0))
    return frequency == p->frequency || frequency == p->actual ? p->actual
                                                               : AX_BUSY;
  e = hx_pwm_frequency(&pwms[p->route], &p->sdk, frequency, p->duty,
                       p->running);
  if (e > 0) {
    p->frequency = frequency;
    p->actual = e;
  } else if (e != AX_ARGUMENT && e != AX_UNSUPPORTED)
    p->poison = 1;
  return e;
}
int32_t hex_pwm_duty(int32_t token, int32_t duty) {
  int e = ready();
  if (e < 0)
    return e;
  int i = find_pwm(token);
  if (i < 0)
    return AX_HANDLE;
  if (duty < 0 || duty > 10000)
    return AX_ARGUMENT;
  if (unsafe_timer(i))
    return AX_CLEANUP;
  Pwm *p = &outputs[i];
  e = hx_pwm_duty(&pwms[p->route], &p->sdk, duty, p->running);
  if (e >= 0)
    p->duty = duty;
  else
    p->poison = 1;
  return e;
}
int32_t hex_pwm_run(int32_t token, int32_t running) {
  int e = ready();
  if (e < 0)
    return e;
  int i = find_pwm(token);
  if (i < 0)
    return AX_HANDLE;
  if (running != 0 && running != 1)
    return AX_ARGUMENT;
  if (unsafe_timer(i))
    return AX_CLEANUP;
  Pwm *p = &outputs[i];
  if (p->running == running)
    return 0;
  e = hx_pwm_run(&pwms[p->route], &p->sdk, running, p->duty, others(i, 1));
  if (e >= 0)
    p->running = running;
  else
    p->poison = 1;
  return e;
}
int32_t hex_pwm_close(int32_t token) {
  int e = ready();
  if (e < 0)
    return e;
  int i = find_pwm(token);
  if (i < 0)
    return AX_HANDLE;
  Pwm *p = &outputs[i];
  e = hx_pwm_close(&pwms[p->route], &p->sdk, others(i, 1));
  if (e < 0)
    return e;
  hex_devices_release_analog(pwms[p->route].pin);
  *p = (Pwm){0};
  return 0;
}
