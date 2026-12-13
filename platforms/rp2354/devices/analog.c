#include "analog_internal.h"
#include "hardware/adc.h"
#include "hardware/clocks.h"
#include "hardware/gpio.h"
#include "hardware/pwm.h"
#include "nilframework_rp2354_devices.h"
#include "pico/time.h"

int hx_adc_validate(const HexAdcRoute *r) {
  int first = NUM_BANK0_GPIOS == 48 ? 40 : 26,
      count = NUM_BANK0_GPIOS == 48 ? 8 : 4;
  return r->unit == 0 && r->channel >= 0 && r->channel < count &&
                 r->pin == first + r->channel
             ? 0
             : AX_ARGUMENT;
}
int hx_adc_same_unit(const HexAdcRoute *a, const HexAdcRoute *b) {
  (void)a;
  (void)b;
  return 1;
}
static unsigned adc_refs;
int hx_adc_open(const HexAdcRoute *r, HexAnalogState *s) {
  if (!adc_refs)
    adc_init();
  adc_gpio_init((unsigned)r->pin);
  adc_refs++;
  s->configured = 1;
  return 0;
}
int hx_adc_read(const HexAdcRoute *r, HexAnalogState *s, uint32_t timeout) {
  adc_select_input((unsigned)r->channel);
  s->period = timeout;
  s->active = 1;
  hw_set_bits(&adc_hw->cs, ADC_CS_START_ONCE_BITS);
  uint64_t started = time_us_64();
  while (!(adc_hw->cs & ADC_CS_READY_BITS)) {
    if (time_us_64() - started >= (uint64_t)timeout * 1000)
      return AX_CLEANUP;
    tight_loop_contents();
  }
  s->active = 0;
  return (adc_hw->cs & ADC_CS_ERR_BITS) ? AX_IO : (int)adc_hw->result;
}
int hx_adc_close(const HexAdcRoute *r, HexAnalogState *s) {
  if (s->active) {
    uint64_t started = time_us_64();
    while (!(adc_hw->cs & ADC_CS_READY_BITS)) {
      if (time_us_64() - started >= (uint64_t)s->period * 1000)
        return AX_CLEANUP;
      tight_loop_contents();
    }
    s->active = 0;
  }
  if (s->configured) {
    gpio_deinit((unsigned)r->pin);
    adc_refs--;
    s->configured = 0;
  }
  return 0;
}
int hx_pwm_validate(const HexPwmRoute *r) {
  return r->pin >= 0 && (unsigned)r->pin < NUM_BANK0_GPIOS &&
                 r->chip == (int)pwm_gpio_to_slice_num((unsigned)r->pin) &&
                 r->hardware_channel == pwm_gpio_to_channel((unsigned)r->pin)
             ? 0
             : AX_ARGUMENT;
}
int hx_pwm_same_timer(const HexPwmRoute *a, const HexPwmRoute *b) {
  return a->chip == b->chip;
}
int hx_pwm_same_output(const HexPwmRoute *a, const HexPwmRoute *b) {
  return a->chip == b->chip && a->hardware_channel == b->hardware_channel;
}
static int plan(int frequency, uint32_t *divider, uint32_t *period) {
  uint64_t clock = clock_get_hz(clk_sys), f = (unsigned)frequency;
  if (frequency <= 0 || !clock)
    return AX_ARGUMENT;
  uint64_t div = (clock * 16 + f * 65535 - 1) / (f * 65535);
  if (div < 16)
    div = 16;
  if (div > 4095)
    return AX_UNSUPPORTED;
  uint64_t count = (clock * 16 + f * div / 2) / (f * div);
  if (count < 2 || count > 65535)
    return AX_UNSUPPORTED;
  *divider = (uint32_t)div;
  *period = (uint32_t)count;
  return (int)((clock * 16 + div * count / 2) / (div * count));
}
static void level(const HexPwmRoute *r, const HexAnalogState *s, int duty) {
  pwm_set_chan_level(
      (unsigned)r->chip, r->hardware_channel,
      (uint16_t)(((uint64_t)s->period * (unsigned)duty + 5000) / 10000));
}
int hx_pwm_prepare(const HexPwmRoute *r,int frequency) {
  uint32_t divider,period;int actual=plan(frequency,&divider,&period);if(actual<0)return actual;
  pwm_config c=pwm_get_default_config();pwm_config_set_clkdiv_int_frac4(&c,divider/16,(uint8_t)(divider%16));pwm_config_set_wrap(&c,(uint16_t)(period-1));pwm_init((unsigned)r->chip,&c,false);return actual;
}
int hx_pwm_open(const HexPwmRoute *r, HexAnalogState *s, int frequency,
                int duty, int first) {
  uint32_t divider, period;
  int actual = plan(frequency, &divider, &period);
  if (actual < 0)
    return actual;
  if (first) {
    pwm_config c = pwm_get_default_config();
    pwm_config_set_clkdiv_int_frac4(&c, divider / 16, (uint8_t)(divider % 16));
    pwm_config_set_wrap(&c, (uint16_t)(period - 1));
    pwm_init((unsigned)r->chip, &c, false);
  }
  s->divider = divider;
  s->period = period;
  level(r, s, duty);
  gpio_init((unsigned)r->pin);
  gpio_put((unsigned)r->pin, 0);
  gpio_set_dir((unsigned)r->pin, true);
  s->configured = 1;
  return actual;
}
int hx_pwm_frequency(const HexPwmRoute *r, HexAnalogState *s, int frequency,
                     int duty, int running) {
  (void)running;
  uint32_t div, period;
  int actual = plan(frequency, &div, &period);
  if (actual < 0)
    return actual;
  pwm_set_clkdiv_int_frac4((unsigned)r->chip, (uint8_t)(div / 16),
                           (uint8_t)(div % 16));
  pwm_set_wrap((unsigned)r->chip, (uint16_t)(period - 1));
  s->divider = div;
  s->period = period;
  level(r, s, duty);
  return actual;
}
int hx_pwm_duty(const HexPwmRoute *r, HexAnalogState *s, int duty,
                int running) {
  (void)running;
  level(r, s, duty);
  return 0;
}
int hx_pwm_run(const HexPwmRoute *r, HexAnalogState *s, int running, int duty,
               int other_running) {
  if (running) {
    level(r, s, duty);
    pwm_set_enabled((unsigned)r->chip, true);
    gpio_set_function((unsigned)r->pin, GPIO_FUNC_PWM);
  } else {
    gpio_set_function((unsigned)r->pin, GPIO_FUNC_SIO);
    gpio_put((unsigned)r->pin, 0);
    gpio_set_dir((unsigned)r->pin, true);
    if (!other_running)
      pwm_set_enabled((unsigned)r->chip, false);
  }
  return 0;
}
int hx_pwm_close(const HexPwmRoute *r, HexAnalogState *s, int other_running) {
  if (s->configured) {
    hx_pwm_run(r, s, 0, 0, other_running);
    pwm_set_chan_level((unsigned)r->chip, r->hardware_channel, 0);
    gpio_deinit((unsigned)r->pin);
    s->configured = 0;
  }
  return 0;
}
