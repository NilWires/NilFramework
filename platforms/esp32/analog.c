#include "analog_internal.h"
#include "nilframework_platform.h"
#if !defined(NILFRAMEWORK_ESP32)
#error ESP32 ADC/PWM backend selected for another platform
#endif
#include "driver/gpio.h"
#include "driver/ledc.h"
#include "esp_adc/adc_oneshot.h"
typedef struct {
  adc_oneshot_unit_handle_t handle;
  unsigned refs;
} Unit;
static Unit units[2];
static int error(esp_err_t e) {
  return e == ESP_OK ? 0 : e == ESP_ERR_TIMEOUT ? AX_TIMEOUT : AX_IO;
}
int hx_adc_validate(const HexAdcRoute *r) {
  adc_unit_t unit;
  adc_channel_t channel;
  if (r->unit < 0 || r->unit >= 2)
    return AX_ARGUMENT;
  return adc_oneshot_io_to_channel(r->pin, &unit, &channel) == ESP_OK &&
                 (int)unit == r->unit && (int)channel == r->channel
             ? 0
             : AX_ARGUMENT;
}
int hx_adc_same_unit(const HexAdcRoute *a, const HexAdcRoute *b) {
  return a->unit == b->unit;
}
int hx_adc_open(const HexAdcRoute *r, HexAnalogState *s) {
  Unit *u = &units[r->unit];
  if (!u->refs) {
    adc_oneshot_unit_init_cfg_t c = {.unit_id = (adc_unit_t)r->unit,
                                     .ulp_mode = ADC_ULP_MODE_DISABLE};
    int e = error(adc_oneshot_new_unit(&c, &u->handle));
    if (e < 0)
      return e;
  }
  u->refs++;
  s->native = u;
  s->configured = 1;
  adc_oneshot_chan_cfg_t c = {.atten = ADC_ATTEN_DB_12,
                              .bitwidth = ADC_BITWIDTH_12};
  return error(
      adc_oneshot_config_channel(u->handle, (adc_channel_t)r->channel, &c));
}
int hx_adc_read(const HexAdcRoute *r, HexAnalogState *s, uint32_t timeout) {
  (void)timeout;
  Unit *u = s->native;
  int value = 0;
  int e = error(adc_oneshot_read(u->handle, (adc_channel_t)r->channel, &value));
  return e < 0 ? e : value;
}
int hx_adc_close(const HexAdcRoute *r, HexAnalogState *s) {
  if (!s->native)
    return 0;
  Unit *u = s->native;
  int e = error(gpio_reset_pin(r->pin));
  if (e < 0)
    return e;
  if (u->refs == 1) {
    e = error(adc_oneshot_del_unit(u->handle));
    if (e < 0)
      return e;
    u->handle = NULL;
  }
  u->refs--;
  s->native = NULL;
  s->configured = 0;
  return 0;
}
int hx_pwm_validate(const HexPwmRoute *r) {
  return GPIO_IS_VALID_OUTPUT_GPIO(r->pin) && r->chip >= 0 &&
                 r->chip < LEDC_TIMER_MAX &&
                 r->hardware_channel < LEDC_CHANNEL_MAX
             ? 0
             : AX_ARGUMENT;
}
int hx_pwm_same_timer(const HexPwmRoute *a, const HexPwmRoute *b) {
  return a->chip == b->chip;
}
int hx_pwm_same_output(const HexPwmRoute *a, const HexPwmRoute *b) {
  return a->hardware_channel == b->hardware_channel;
}
static uint32_t level(int duty) {
  return (uint32_t)(((uint64_t)(unsigned)duty * 1024 + 5000) / 10000);
}
int hx_pwm_prepare(const HexPwmRoute *r,int frequency) {
  if(frequency<1)return AX_ARGUMENT;
  ledc_timer_config_t c={.speed_mode=LEDC_LOW_SPEED_MODE,.timer_num=(ledc_timer_t)r->chip,.duty_resolution=LEDC_TIMER_10_BIT,.freq_hz=(uint32_t)frequency,.clk_cfg=LEDC_AUTO_CLK};
  int e=error(ledc_timer_config(&c));if(e<0)return e;
  uint32_t actual=ledc_get_freq(LEDC_LOW_SPEED_MODE,(ledc_timer_t)r->chip);return actual && actual<=INT32_MAX?(int)actual:AX_IO;
}
int hx_pwm_open(const HexPwmRoute *r, HexAnalogState *s, int frequency,
                int duty, int first) {
  (void)duty;
  /* The SDK validates clock/divider feasibility for this SoC and resolution.
     A hard 20kHz ceiling incorrectly rejected valid 40kHz LED configurations. */
  if (frequency < 1)
    return AX_UNSUPPORTED;
  if (first) {
    ledc_timer_config_t c = {.speed_mode = LEDC_LOW_SPEED_MODE,
                             .timer_num = (ledc_timer_t)r->chip,
                             .duty_resolution = LEDC_TIMER_10_BIT,
                             .freq_hz = (uint32_t)frequency,
                             .clk_cfg = LEDC_AUTO_CLK};
    int e = error(ledc_timer_config(&c));
    if (e < 0)
      return e;
  }
  s->configured = 1;
  ledc_channel_config_t c = {.gpio_num = r->pin,
                             .speed_mode = LEDC_LOW_SPEED_MODE,
                             .channel = (ledc_channel_t)r->hardware_channel,
                             .intr_type = LEDC_INTR_DISABLE,
                             .timer_sel = (ledc_timer_t)r->chip,
                             .duty = 0,
                             .hpoint = 0};
  int e = error(ledc_channel_config(&c));
  if (e < 0)
    return e;
  s->configured = 2;
  uint32_t actual = ledc_get_freq(LEDC_LOW_SPEED_MODE, (ledc_timer_t)r->chip);
  return actual ? (int)actual : AX_IO;
}
int hx_pwm_frequency(const HexPwmRoute *r, HexAnalogState *s, int frequency,
                     int duty, int running) {
  (void)s;
  (void)duty;
  (void)running;
  if (frequency < 1)
    return AX_UNSUPPORTED;
  int e = error(ledc_set_freq(LEDC_LOW_SPEED_MODE, (ledc_timer_t)r->chip,
                              (uint32_t)frequency));
  if (e < 0)
    return e;
  uint32_t actual = ledc_get_freq(LEDC_LOW_SPEED_MODE, (ledc_timer_t)r->chip);
  return actual ? (int)actual : AX_IO;
}
/* The serialized owner can use the basic API without installing a fade ISR or
   allocating per-channel fade semaphores. No external LEDC clients may race it.
 */
static int apply_duty(const HexPwmRoute *r, int duty) {
  int e = error(ledc_set_duty(
      LEDC_LOW_SPEED_MODE, (ledc_channel_t)r->hardware_channel, level(duty)));
  if (e < 0)
    return e;
  return error(ledc_update_duty(LEDC_LOW_SPEED_MODE,
                                (ledc_channel_t)r->hardware_channel));
}
int hx_pwm_duty(const HexPwmRoute *r, HexAnalogState *s, int duty,
                int running) {
  (void)s;
  if (!running)
    return 0;
  return apply_duty(r, duty);
}
int hx_pwm_run(const HexPwmRoute *r, HexAnalogState *s, int running, int duty,
               int other_running) {
  (void)s;
  if (running) {
    int e =
        error(ledc_timer_resume(LEDC_LOW_SPEED_MODE, (ledc_timer_t)r->chip));
    if (e < 0)
      return e;
    return apply_duty(r, duty);
  }
  int e = error(
      ledc_stop(LEDC_LOW_SPEED_MODE, (ledc_channel_t)r->hardware_channel, 0));
  if (e < 0)
    return e;
  return other_running ? 0
                       : error(ledc_timer_pause(LEDC_LOW_SPEED_MODE,
                                                (ledc_timer_t)r->chip));
}
int hx_pwm_close(const HexPwmRoute *r, HexAnalogState *s, int other_running) {
  if (!s->configured)
    return 0;
  if (s->configured >= 2) {
    int e = hx_pwm_run(r, s, 0, 0, other_running);
    if (e < 0)
      return e;
  }
  int e = error(gpio_reset_pin(r->pin));
  if (e >= 0)
    s->configured = 0;
  return e;
}
