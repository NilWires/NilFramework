#include "analog_internal.h"
#include "nilframework_platform.h"
#if !defined(NILFRAMEWORK_STM32)
#error STM32 ADC/PWM backend selected for another platform
#endif
#include "nilframework_stm32_hal.h"
static int error(HAL_StatusTypeDef e) {
  return e == HAL_OK ? 0 : e == HAL_TIMEOUT ? AX_TIMEOUT : AX_IO;
}
/* F4 HAL board contract: ADC initialized for 12-bit single conversion,
 * timer clocks/MSP/NVIC belong to the board. Pins use encoded port*16+bit. */
/* GPIO ports are resolved by the base board config, not inferred addresses. */
extern void *hex_devices_gpio_port(int pin);
static uint32_t adc_channel(int n){
#if HX_STM32_MODERN
 static const uint32_t channels[]={ADC_CHANNEL_0,ADC_CHANNEL_1,ADC_CHANNEL_2,ADC_CHANNEL_3,ADC_CHANNEL_4,ADC_CHANNEL_5,ADC_CHANNEL_6,ADC_CHANNEL_7,ADC_CHANNEL_8,ADC_CHANNEL_9,ADC_CHANNEL_10,ADC_CHANNEL_11,ADC_CHANNEL_12,ADC_CHANNEL_13,ADC_CHANNEL_14,ADC_CHANNEL_15};return channels[n];
#else
 return (uint32_t)n;
#endif
}
int hx_adc_validate(const HexAdcRoute *r) {
  ADC_HandleTypeDef *h = r->instance;
  return h && IS_ADC_ALL_INSTANCE(h->Instance) &&
                 h->Init.Resolution == ADC_RESOLUTION_12B &&
#if !defined(NILFRAMEWORK_STM32_H7) || defined(ADC_VER_V5_V90)
                 /* H74x/H75x have no such field: ConversionDataManagement below covers it. */
                 !h->Init.DMAContinuousRequests &&
#endif
                 !h->Init.ScanConvMode &&
                 !h->Init.ContinuousConvMode &&
                 h->Init.ExternalTrigConvEdge ==
                     ADC_EXTERNALTRIGCONVEDGE_NONE &&
                 h->Init.NbrOfConversion == 1 &&
#if defined(NILFRAMEWORK_STM32_H7)
                 h->Init.LeftBitShift == ADC_LEFTBITSHIFT_NONE && h->Init.ConversionDataManagement==ADC_CONVERSIONDATA_DR &&
#else
                 h->Init.DataAlign == ADC_DATAALIGN_RIGHT &&
#endif
                 r->channel >= 0 &&
                 r->channel <= 15 && hex_devices_gpio_port(r->pin)
             ? 0
             : AX_ARGUMENT;
}
int hx_adc_same_unit(const HexAdcRoute *a, const HexAdcRoute *b) {
  return ((ADC_HandleTypeDef *)a->instance)->Instance ==
         ((ADC_HandleTypeDef *)b->instance)->Instance;
}
int hx_adc_open(const HexAdcRoute *r, HexAnalogState *s) {
  GPIO_InitTypeDef c = {.Pin = 1u << (r->pin % 16),
                        .Mode = GPIO_MODE_ANALOG,
                        .Pull = GPIO_NOPULL};
  HAL_GPIO_Init(hex_devices_gpio_port(r->pin), &c);
  s->configured = 1;
  return 0;
}
int hx_adc_read(const HexAdcRoute *r, HexAnalogState *s, uint32_t timeout) {
  ADC_HandleTypeDef *h = r->instance;
  ADC_ChannelConfTypeDef c={.Channel=adc_channel(r->channel),
#if defined(NILFRAMEWORK_STM32_G0)
 /* ADC_SCAN_DISABLE uses the configurable sequencer, not the fixed-channel
    bitset. Replace rank 1 on every read, including switches between routes. */
 .Rank=ADC_REGULAR_RANK_1,.SamplingTime=ADC_SAMPLINGTIME_COMMON_1
#elif defined(NILFRAMEWORK_STM32_G4)
 .Rank=ADC_REGULAR_RANK_1,.SamplingTime=ADC_SAMPLETIME_247CYCLES_5,.SingleDiff=ADC_SINGLE_ENDED,.OffsetNumber=ADC_OFFSET_NONE
#elif defined(NILFRAMEWORK_STM32_H7)
 .Rank=ADC_REGULAR_RANK_1,.SamplingTime=ADC_SAMPLETIME_810CYCLES_5,.SingleDiff=ADC_SINGLE_ENDED,.OffsetNumber=ADC_OFFSET_NONE
#else
 .Rank=1,.SamplingTime=ADC_SAMPLETIME_480CYCLES
#endif
 };
  int e = error(HAL_ADC_ConfigChannel(h, &c));
  if (e < 0)
    return e;
  e = error(HAL_ADC_Start(h));
  if (e < 0)
    return e;
  s->active = 1;
  e = error(HAL_ADC_PollForConversion(h, timeout));
  int value = e < 0 ? e : (int)HAL_ADC_GetValue(h);
  if (HAL_ADC_Stop(h) != HAL_OK)
    return AX_CLEANUP;
  s->active = 0;
  return value;
}
int hx_adc_close(const HexAdcRoute *r, HexAnalogState *s) {
  if (s->active) {
    if (HAL_ADC_Stop(r->instance) != HAL_OK)
      return AX_CLEANUP;
    s->active = 0;
  }
  if (s->configured) {
    HAL_GPIO_DeInit(hex_devices_gpio_port(r->pin), 1u << (r->pin % 16));
    s->configured = 0;
  }
  return 0;
}
int hx_pwm_validate(const HexPwmRoute *r) {
  TIM_HandleTypeDef *h = r->instance;
  return h && IS_TIM_CCX_INSTANCE(h->Instance, r->hardware_channel) &&
                 r->clock_hz && r->alternate <= 15 &&
                 r->hardware_channel <= TIM_CHANNEL_4 &&
                 (r->hardware_channel % 4) == 0 && hex_devices_gpio_port(r->pin)
             ? 0
             : AX_ARGUMENT;
}
int hx_pwm_same_timer(const HexPwmRoute *a, const HexPwmRoute *b) {
  return ((TIM_HandleTypeDef *)a->instance)->Instance ==
         ((TIM_HandleTypeDef *)b->instance)->Instance;
}
int hx_pwm_same_output(const HexPwmRoute *a, const HexPwmRoute *b) {
  return hx_pwm_same_timer(a, b) && a->hardware_channel == b->hardware_channel;
}
static int plan(const HexPwmRoute *r, int frequency, uint32_t *divider,
                uint32_t *period) {
  uint64_t f = (unsigned)frequency, clock = r->clock_hz;
  if (frequency <= 0)
    return AX_ARGUMENT;
  uint64_t div = (clock + f * 65535 - 1) / (f * 65535);
  if (!div)
    div = 1;
  if (div > 65536)
    return AX_UNSUPPORTED;
  uint64_t count = (clock + f * div / 2) / (f * div);
  if (count < 2 || count > 65535)
    return AX_UNSUPPORTED;
  *divider = (uint32_t)div;
  *period = (uint32_t)count;
  return (int)((clock + div * count / 2) / (div * count));
}
static uint32_t level(const HexAnalogState *s, int duty) {
  return (uint32_t)(((uint64_t)s->period * (unsigned)duty + 5000) / 10000);
}
static int configure(const HexPwmRoute *r, HexAnalogState *s, int frequency,
                     int first) {
  uint32_t div, count;
  int actual = plan(r, frequency, &div, &count);
  if (actual < 0)
    return actual;
  if (first) {
    TIM_HandleTypeDef *h = r->instance;
    h->Init.Prescaler = div - 1;
    h->Init.Period = count - 1;
    h->Init.CounterMode = TIM_COUNTERMODE_UP;
    h->Init.ClockDivision = TIM_CLOCKDIVISION_DIV1;
    h->Init.AutoReloadPreload = TIM_AUTORELOAD_PRELOAD_ENABLE;
    int e = error(HAL_TIM_PWM_Init(h));
    if (e < 0)
      return e;
  }
  s->period = count;
  s->divider = div;
  return actual;
}
int hx_pwm_prepare(const HexPwmRoute *r,int frequency) {
  HexAnalogState state={0};return configure(r,&state,frequency,1);
}
int hx_pwm_open(const HexPwmRoute *r, HexAnalogState *s, int frequency,
                int duty, int first) {
  int actual = configure(r, s, frequency, first);
  if (actual < 0)
    return actual;
  TIM_OC_InitTypeDef c = {.OCMode = TIM_OCMODE_PWM1,
                          .Pulse = level(s, duty),
                          .OCPolarity = TIM_OCPOLARITY_HIGH,
                          .OCFastMode = TIM_OCFAST_DISABLE};
  int e =
      error(HAL_TIM_PWM_ConfigChannel(r->instance, &c, r->hardware_channel));
  if (e < 0)
    return e;
  GPIO_InitTypeDef g = {.Pin = 1u << (r->pin % 16),
                        .Mode = GPIO_MODE_AF_PP,
                        .Pull = GPIO_NOPULL,
                        .Speed = GPIO_SPEED_FREQ_LOW,
                        .Alternate = r->alternate};
  HAL_GPIO_Init(hex_devices_gpio_port(r->pin), &g);
  s->configured = 1;
  return actual;
}
int hx_pwm_frequency(const HexPwmRoute *r, HexAnalogState *s, int frequency,
                     int duty, int running) {
  uint32_t div, period;
  int planned = plan(r, frequency, &div, &period);
  if (planned < 0)
    return planned;
  if (running) {
    int e = error(HAL_TIM_PWM_Stop(r->instance, r->hardware_channel));
    if (e < 0)
      return e;
    s->active = 0;
  }
  int actual = configure(r, s, frequency, 1);
  if (actual < 0)
    return actual;
  __HAL_TIM_SET_COMPARE((TIM_HandleTypeDef *)r->instance, r->hardware_channel,
                        level(s, duty));
  if (running) {
    int e = error(HAL_TIM_PWM_Start(r->instance, r->hardware_channel));
    if (e < 0)
      return e;
    s->active = 1;
  }
  return actual;
}
int hx_pwm_duty(const HexPwmRoute *r, HexAnalogState *s, int duty,
                int running) {
  (void)running;
  __HAL_TIM_SET_COMPARE((TIM_HandleTypeDef *)r->instance, r->hardware_channel,
                        level(s, duty));
  return 0;
}
int hx_pwm_run(const HexPwmRoute *r, HexAnalogState *s, int running, int duty,
               int other_running) {
  (void)other_running;
  if (running)
    __HAL_TIM_SET_COMPARE((TIM_HandleTypeDef *)r->instance, r->hardware_channel,
                          level(s, duty));
  int e = error(running ? HAL_TIM_PWM_Start(r->instance, r->hardware_channel)
                        : HAL_TIM_PWM_Stop(r->instance, r->hardware_channel));
  if (e >= 0)
    s->active = running;
  return e;
}
int hx_pwm_close(const HexPwmRoute *r, HexAnalogState *s, int other_running) {
  (void)other_running;
  if (s->active) {
    int e = error(HAL_TIM_PWM_Stop(r->instance, r->hardware_channel));
    if (e < 0)
      return e;
    s->active = 0;
  }
  if (s->configured) {
    HAL_GPIO_DeInit(hex_devices_gpio_port(r->pin), 1u << (r->pin % 16));
    s->configured = 0;
  }
  return 0;
}
