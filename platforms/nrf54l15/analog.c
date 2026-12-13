#include "analog_internal.h"
#include "nilframework_nrf54.h"
#include <errno.h>
#include <zephyr/drivers/adc.h>
#include <zephyr/drivers/pwm.h>
#include <zephyr/dt-bindings/adc/nrf-saadc-nrf54l.h>
#include <zephyr/kernel.h>
#include <zephyr/pm/device.h>
/* One SAADC transaction at a time. Its DMA buffer and signal outlive a
 * timed-out caller; cleanup cannot release the pin until completion. */
typedef struct {
  int used, pending;
  int16_t sample;
  struct k_poll_signal signal;
  struct adc_sequence sequence;
} Input;
static Input inputs[8];
static const int pins[8] = {36, 37, 38, 39, 43, 44, 45, 46};
int hx_adc_validate(const HexAdcRoute *r) {
  const HnDevice *b = r->instance;
  return b && b->device && device_is_ready(b->device) && r->unit == 0 &&
                 r->channel >= 0 && r->channel < 8 && pins[r->channel] == r->pin
             ? 0
             : AX_ARGUMENT;
}
int hx_adc_same_unit(const HexAdcRoute *a, const HexAdcRoute *b) {
  return ((HnDevice *)a->instance)->device == ((HnDevice *)b->instance)->device;
}
int hx_adc_open(const HexAdcRoute *r, HexAnalogState *s) {
  Input *n = &inputs[r->channel];
  if (n->used)
    return AX_BUSY;
  int e = hn_claim(r->instance);
  if (e)
    return e;
  *n = (Input){.used = 1};
  s->native = n;
  s->configured = 1;
  struct adc_channel_cfg config = {.gain = ADC_GAIN_1_4,
                                   .reference = ADC_REF_INTERNAL,
                                   .acquisition_time = ADC_ACQ_TIME_DEFAULT,
                                   .channel_id = r->channel,
                                   .input_positive =
                                       NRF_SAADC_AIN0 + r->channel};
  return hn_error(
      adc_channel_setup(((HnDevice *)r->instance)->device, &config));
}
static int completed(Input *n, int *result) {
  unsigned signaled;
  k_poll_signal_check(&n->signal, &signaled, result);
  return signaled != 0;
}
int hx_adc_read(const HexAdcRoute *r, HexAnalogState *s, uint32_t timeout) {
  Input *n = s->native;
  for (int i = 0; i < 8; i++)
    if (inputs[i].pending)
      return AX_BUSY;
  k_poll_signal_init(&n->signal);
  n->sequence = (struct adc_sequence){.channels = 1u << r->channel,
                                      .buffer = &n->sample,
                                      .buffer_size = sizeof(n->sample),
                                      .resolution = 12};
  n->pending = 1;
  int e = adc_read_async(((HnDevice *)r->instance)->device, &n->sequence,
                         &n->signal);
  if (e) {
    n->pending = 0;
    return hn_error(e);
  }
  struct k_poll_event event = K_POLL_EVENT_INITIALIZER(
      K_POLL_TYPE_SIGNAL, K_POLL_MODE_NOTIFY_ONLY, &n->signal);
  e = k_poll(&event, 1, K_MSEC(timeout));
  int result = 0;
  if (!completed(n, &result))
    return AX_CLEANUP;
  n->pending = 0;
  if (e || result)
    return hn_error(result ? result : e);
  return n->sample < 0 ? 0 : n->sample > 4095 ? 4095 : n->sample;
}
int hx_adc_close(const HexAdcRoute *r, HexAnalogState *s) {
  Input *n = s->native;
  if (!n)
    return 0;
  int result;
  if (n->pending && !completed(n, &result))
    return AX_CLEANUP;
  *n = (Input){0};
  hn_release(r->instance);
  s->native = NULL;
  s->configured = 0;
  return 0;
}
int hx_pwm_validate(const HexPwmRoute *r) {
  const HnPwm *b = r->instance;
  return b && device_is_ready(b->ip.device) && r->pin == b->pin &&
                 r->pin / 32 == 1 &&
                 r->hardware_channel == (uint32_t)b->channel &&
                 b->channel >= 0 && b->channel < 4
             ? 0
             : AX_ARGUMENT;
}
int hx_pwm_same_timer(const HexPwmRoute *a, const HexPwmRoute *b) {
  return ((HnPwm *)a->instance)->ip.hardware_id ==
         ((HnPwm *)b->instance)->ip.hardware_id;
}
int hx_pwm_same_output(const HexPwmRoute *a, const HexPwmRoute *b) {
  return hx_pwm_same_timer(a, b) && a->hardware_channel == b->hardware_channel;
}
int hx_pwm_prepare(const HexPwmRoute *r, int hz) {
  (void)r;
  (void)hz;
  return AX_UNSUPPORTED;
}
static int set(const HexPwmRoute *r, HexAnalogState *s, int duty, int running) {
  const HnPwm *b = r->instance;
  uint32_t pulse = running ? (uint32_t)((uint64_t)s->period * duty / 10000) : 0;
  return hn_error(
      pwm_set_cycles(b->ip.device, b->channel, s->period, pulse, 0));
}
int hx_pwm_frequency(const HexPwmRoute *r, HexAnalogState *s, int hz, int duty,
                     int running) {
  const HnPwm *b = r->instance;
  uint64_t rate;
  int e = pwm_get_cycles_per_sec(b->ip.device, b->channel, &rate);
  if (e)
    return hn_error(e);
  /* nrfx PWM: 15-bit countertop, divider power-of-two up to 128. Use an
     exactly representable period so the returned rate describes hardware. */
  if (hz <= 0 || rate > UINT32_MAX)
    return AX_UNSUPPORTED;
  uint64_t period = rate / (unsigned)hz;
  unsigned divider = 1;
  while (period / divider > 32767 && divider < 128)
    divider *= 2;
  period = period / divider * divider;
  if (period < divider || period / divider > 32767 || period > UINT32_MAX)
    return AX_UNSUPPORTED;
  uint32_t old = s->period;
  s->period = (uint32_t)period;
  e = set(r, s, duty, running);
  if (e) {
    s->period = old;
    return e;
  }
  return (int)(rate / period);
}
int hx_pwm_open(const HexPwmRoute *r, HexAnalogState *s, int hz, int duty,
                int first) {
  (void)first;
  const HnPwm *b = r->instance;
  int e = hn_claim(&b->ip);
  if (e)
    return e;
  s->native = (void *)b;
  s->configured = 1;
  e = pm_device_action_run(b->ip.device, PM_DEVICE_ACTION_RESUME);
  if (e && e != -EALREADY)
    return hn_error(e);
  return hx_pwm_frequency(r, s, hz, duty, 0);
}
int hx_pwm_duty(const HexPwmRoute *r, HexAnalogState *s, int duty,
                int running) {
  return set(r, s, duty, running);
}
int hx_pwm_run(const HexPwmRoute *r, HexAnalogState *s, int running, int duty,
               int other) {
  (void)other;
  return set(r, s, duty, running);
}
int hx_pwm_close(const HexPwmRoute *r, HexAnalogState *s, int other) {
  (void)other;
  if (!s->native)
    return 0;
  int e = set(r, s, 0, 0);
  if (e)
    return e;
  /* pwm_set_cycles(0%) requests an asynchronous STOP in nrfx. Suspend waits
     for STOPPED before pin ownership is returned to the application. */
  e = pm_device_action_run(((HnPwm *)r->instance)->ip.device,
                           PM_DEVICE_ACTION_SUSPEND);
  if (e && e != -EALREADY)
    return AX_CLEANUP;
  hn_release(&((HnPwm *)r->instance)->ip);
  s->native = NULL;
  s->configured = 0;
  return 0;
}
