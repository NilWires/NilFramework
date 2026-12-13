#include "analog_sdk.h"
static unsigned faults;
static int sample = 2048, units, selected;
int model_selected_channel(void) { return selected; }
static int levels[32], running[32];
int analog_fault(int id) {
  unsigned bit = 1u << id;
  if (faults & bit) {
    faults &= ~bit;
    return 1;
  }
  return 0;
}
void model_fault(int id) { faults |= 1u << id; }
void model_sample(int value) {
  sample = value;
#if defined(NILFRAMEWORK_RP2354)
  analog_adc_hw.cs = ADC_CS_READY_BITS;
#endif
}
int model_pwm_level(int channel) { return levels[channel]; }
int model_pwm_running(int channel) { return running[channel]; }
int model_units(void) { return units; }
#if defined(NILFRAMEWORK_RP2354)
adc_hw_t analog_adc_hw;
void hw_set_bits(volatile uint32_t *reg, uint32_t bits) {
  *reg |= bits;
  if (!analog_fault(3)) {
    analog_adc_hw.cs = ADC_CS_READY_BITS;
    analog_adc_hw.result = (unsigned)sample;
  } else
    analog_adc_hw.cs = 0;
}
void adc_init(void) { analog_adc_hw.cs = ADC_CS_READY_BITS; }
void adc_gpio_init(uint p) { (void)p; }
void adc_select_input(uint p) { selected = (int)p; }
uint pwm_gpio_to_slice_num(uint p) {
  return p < 32 ? (p >> 1) & 7 : 8 + ((p >> 1) & 3);
}
uint pwm_gpio_to_channel(uint p) { return p & 1; }
pwm_config pwm_get_default_config(void) { return (pwm_config){16, 65535}; }
void pwm_config_set_clkdiv_int_frac4(pwm_config *c, uint32_t div,
                                     uint8_t frac) {
  c->div = div * 16 + frac;
}
void pwm_config_set_wrap(pwm_config *c, uint16_t top) { c->top = top; }
void pwm_init(uint slice, pwm_config *c, bool run) {
  (void)c;
  running[slice] = run;
}
void pwm_set_clkdiv_int_frac4(uint slice, uint8_t div, uint8_t frac) {
  (void)slice;
  (void)div;
  (void)frac;
}
void pwm_set_wrap(uint slice, uint16_t top) {
  (void)slice;
  (void)top;
}
void pwm_set_chan_level(uint slice, uint ch, uint16_t v) {
  levels[slice * 2 + ch] = v;
}
void pwm_set_enabled(uint slice, bool run) { running[slice] = run; }
#else
static int unit_token[2], freq[4];
esp_err_t adc_oneshot_io_to_channel(int pin, adc_unit_t *u, adc_channel_t *c) {
  if (pin < 0 || pin > 4)
    return -1;
  *u = 0;
  *c = pin;
  return ESP_OK;
}
esp_err_t adc_oneshot_new_unit(const adc_oneshot_unit_init_cfg_t *c,
                               adc_oneshot_unit_handle_t *h) {
  if (analog_fault(1))
    return -1;
  units++;
  *h = &unit_token[c->unit_id];
  return ESP_OK;
}
esp_err_t adc_oneshot_config_channel(adc_oneshot_unit_handle_t h,
                                     adc_channel_t ch,
                                     const adc_oneshot_chan_cfg_t *c) {
  (void)h;
  (void)ch;
  return c->bitwidth == 12 && !analog_fault(2) ? ESP_OK : -1;
}
esp_err_t adc_oneshot_read(adc_oneshot_unit_handle_t h, adc_channel_t ch,
                           int *value) {
  (void)h;
  selected = ch;
  if (analog_fault(3))
    return ESP_ERR_TIMEOUT;
  *value = sample;
  return ESP_OK;
}
esp_err_t adc_oneshot_del_unit(adc_oneshot_unit_handle_t h) {
  (void)h;
  if (analog_fault(4))
    return -1;
  units--;
  return ESP_OK;
}
esp_err_t ledc_timer_config(const ledc_timer_config_t *c) {
  if (analog_fault(5))
    return -1;
  freq[c->timer_num] = (int)c->freq_hz;
  return ESP_OK;
}
esp_err_t ledc_channel_config(const ledc_channel_config_t *c) {
  if (analog_fault(6))
    return -1;
  levels[c->channel] = (int)c->duty;
  running[c->channel] = 0;
  return ESP_OK;
}
uint32_t ledc_get_freq(int mode, ledc_timer_t t) {
  (void)mode;
  return (uint32_t)freq[t];
}
esp_err_t ledc_set_freq(int mode, ledc_timer_t t, uint32_t f) {
  (void)mode;
  if (analog_fault(7))
    return -1;
  freq[t] = (int)f;
  return ESP_OK;
}
esp_err_t ledc_set_duty(int mode, ledc_channel_t ch, uint32_t duty) {
  (void)mode;
  if (analog_fault(8))
    return -1;
  levels[ch] = (int)duty;
  return ESP_OK;
}
esp_err_t ledc_update_duty(int mode, ledc_channel_t ch) {
  (void)mode;
  if (analog_fault(10))
    return -1;
  running[ch] = 1;
  return ESP_OK;
}
esp_err_t ledc_stop(int mode, ledc_channel_t ch, uint32_t idle) {
  (void)mode;
  (void)idle;
  if (analog_fault(9))
    return -1;
  levels[ch] = running[ch] = 0;
  return ESP_OK;
}
esp_err_t ledc_timer_pause(int mode, ledc_timer_t t) {
  (void)mode;
  (void)t;
  return ESP_OK;
}
esp_err_t ledc_timer_resume(int mode, ledc_timer_t t) {
  (void)mode;
  (void)t;
  return ESP_OK;
}
HAL_StatusTypeDef HAL_ADC_ConfigChannel(ADC_HandleTypeDef *h,
                                        ADC_ChannelConfTypeDef *c) {
  (void)h;
  selected = (int)c->Channel;
  return analog_fault(2) ? HAL_ERROR : HAL_OK;
}
HAL_StatusTypeDef HAL_ADC_Start(ADC_HandleTypeDef *h) {
  (void)h;
  return analog_fault(1) ? HAL_ERROR : HAL_OK;
}
HAL_StatusTypeDef HAL_ADC_PollForConversion(ADC_HandleTypeDef *h,
                                            uint32_t timeout) {
  (void)h;
  (void)timeout;
  return analog_fault(3) ? HAL_TIMEOUT : HAL_OK;
}
uint32_t HAL_ADC_GetValue(ADC_HandleTypeDef *h) {
  (void)h;
  return (uint32_t)sample;
}
HAL_StatusTypeDef HAL_ADC_Stop(ADC_HandleTypeDef *h) {
  (void)h;
  return analog_fault(4) ? HAL_ERROR : HAL_OK;
}
HAL_StatusTypeDef HAL_TIM_PWM_Init(TIM_HandleTypeDef *h) {
  (void)h;
  return analog_fault(5) ? HAL_ERROR : HAL_OK;
}
HAL_StatusTypeDef HAL_TIM_PWM_ConfigChannel(TIM_HandleTypeDef *h,
                                            TIM_OC_InitTypeDef *c,
                                            uint32_t channel) {
  if (analog_fault(6))
    return HAL_ERROR;
  h->compare[channel / 4] = c->Pulse;
  levels[channel / 4] = (int)c->Pulse;
  return HAL_OK;
}
HAL_StatusTypeDef HAL_TIM_PWM_Start(TIM_HandleTypeDef *h, uint32_t channel) {
  (void)h;
  if (analog_fault(8))
    return HAL_ERROR;
  running[channel / 4] = 1;
  return HAL_OK;
}
HAL_StatusTypeDef HAL_TIM_PWM_Stop(TIM_HandleTypeDef *h, uint32_t channel) {
  (void)h;
  if (analog_fault(9))
    return HAL_ERROR;
  running[channel / 4] = 0;
  return HAL_OK;
}
void analog_set_compare(TIM_HandleTypeDef *h, uint32_t channel,
                        uint32_t value) {
  h->compare[channel / 4] = value;
  levels[channel / 4] = (int)value;
}
#endif
