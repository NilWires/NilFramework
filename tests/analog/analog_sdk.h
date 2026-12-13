#ifndef HEX_ANALOG_SDK_MODEL_H
#define HEX_ANALOG_SDK_MODEL_H
#include <stddef.h>
#include <stdint.h>
int analog_fault(int id);
void model_fault(int id);
void model_sample(int value);
int model_pwm_level(int channel);
int model_pwm_running(int channel);
int model_units(void);
int model_selected_channel(void);
#if defined(NILFRAMEWORK_RP2354)
#include "pico/platform.h"
#define GPIO_FUNC_PWM 4
typedef struct {
  volatile uint32_t cs, result;
} adc_hw_t;
extern adc_hw_t analog_adc_hw;
#define adc_hw (&analog_adc_hw)
#define ADC_CS_START_ONCE_BITS 4u
#define ADC_CS_READY_BITS 1u
#define ADC_CS_ERR_BITS 2u
void hw_set_bits(volatile uint32_t *, uint32_t);
void adc_init(void);
void adc_gpio_init(uint);
void adc_select_input(uint);
typedef struct {
  uint32_t div, top;
} pwm_config;
uint pwm_gpio_to_slice_num(uint);
uint pwm_gpio_to_channel(uint);
pwm_config pwm_get_default_config(void);
void pwm_config_set_clkdiv_int_frac4(pwm_config *, uint32_t, uint8_t);
void pwm_config_set_wrap(pwm_config *, uint16_t);
void pwm_init(uint, pwm_config *, bool);
void pwm_set_clkdiv_int_frac4(uint, uint8_t, uint8_t);
void pwm_set_wrap(uint, uint16_t);
void pwm_set_chan_level(uint, uint, uint16_t);
void pwm_set_enabled(uint, bool);
#else
#include "../ports/sdk_model.h"
typedef int adc_unit_t;
typedef int adc_channel_t;
typedef void *adc_oneshot_unit_handle_t;
typedef struct {
  adc_unit_t unit_id;
  int ulp_mode;
} adc_oneshot_unit_init_cfg_t;
typedef struct {
  int atten, bitwidth;
} adc_oneshot_chan_cfg_t;
#define ADC_ULP_MODE_DISABLE 0
#define ADC_ATTEN_DB_12 12
#define ADC_BITWIDTH_12 12
esp_err_t adc_oneshot_io_to_channel(int, adc_unit_t *, adc_channel_t *);
esp_err_t adc_oneshot_new_unit(const adc_oneshot_unit_init_cfg_t *,
                               adc_oneshot_unit_handle_t *);
esp_err_t adc_oneshot_config_channel(adc_oneshot_unit_handle_t, adc_channel_t,
                                     const adc_oneshot_chan_cfg_t *);
esp_err_t adc_oneshot_read(adc_oneshot_unit_handle_t, adc_channel_t, int *);
esp_err_t adc_oneshot_del_unit(adc_oneshot_unit_handle_t);
typedef int ledc_timer_t;
typedef int ledc_channel_t;
#define LEDC_TIMER_MAX 4
#define LEDC_CHANNEL_MAX 8
#define LEDC_LOW_SPEED_MODE 0
#define LEDC_TIMER_10_BIT 10
#define LEDC_AUTO_CLK 0
#define LEDC_INTR_DISABLE 0
typedef struct {
  int speed_mode, timer_num, duty_resolution;
  uint32_t freq_hz;
  int clk_cfg;
} ledc_timer_config_t;
typedef struct {
  int gpio_num, speed_mode, channel, intr_type, timer_sel;
  uint32_t duty;
  int hpoint;
} ledc_channel_config_t;
esp_err_t ledc_timer_config(const ledc_timer_config_t *);
esp_err_t ledc_channel_config(const ledc_channel_config_t *);
uint32_t ledc_get_freq(int, ledc_timer_t);
esp_err_t ledc_set_freq(int, ledc_timer_t, uint32_t);
esp_err_t ledc_set_duty(int, ledc_channel_t, uint32_t);
esp_err_t ledc_update_duty(int, ledc_channel_t);
esp_err_t ledc_stop(int, ledc_channel_t, uint32_t);
esp_err_t ledc_timer_pause(int, ledc_timer_t);
esp_err_t ledc_timer_resume(int, ledc_timer_t);
typedef struct {
  uint32_t DMAContinuousRequests, Resolution, ScanConvMode, ContinuousConvMode,
      ExternalTrigConvEdge, NbrOfConversion, DataAlign;
} ADC_InitTypeDef;
typedef struct {
  void *Instance;
  ADC_InitTypeDef Init;
} ADC_HandleTypeDef;
typedef struct {
  uint32_t Channel, Rank, SamplingTime;
} ADC_ChannelConfTypeDef;
#define ADC_RESOLUTION_12B 0
#define IS_ADC_ALL_INSTANCE(p) ((p) != NULL)
#define IS_TIM_CCX_INSTANCE(p, c) ((p) != NULL && (c) <= 12 && ((c) % 4) == 0)
#define ADC_EXTERNALTRIGCONVEDGE_NONE 0
#define ADC_DATAALIGN_RIGHT 0
#define ADC_SAMPLETIME_480CYCLES 480
#define GPIO_MODE_ANALOG 30
#define GPIO_MODE_AF_PP 31
#define TIM_CHANNEL_1 0u
#define TIM_CHANNEL_2 4u
#define TIM_CHANNEL_4 12u
#define TIM_COUNTERMODE_UP 0
#define TIM_CLOCKDIVISION_DIV1 0
#define TIM_AUTORELOAD_PRELOAD_ENABLE 1
#define TIM_OCMODE_PWM1 6
#define TIM_OCPOLARITY_HIGH 0
#define TIM_OCFAST_DISABLE 0
typedef struct {
  uint32_t Prescaler, Period, CounterMode, ClockDivision, AutoReloadPreload;
} TIM_Base_InitTypeDef;
typedef struct {
  void *Instance;
  TIM_Base_InitTypeDef Init;
  uint32_t compare[4];
} TIM_HandleTypeDef;
typedef struct {
  uint32_t OCMode, Pulse, OCPolarity, OCFastMode;
} TIM_OC_InitTypeDef;
HAL_StatusTypeDef HAL_ADC_ConfigChannel(ADC_HandleTypeDef *,
                                        ADC_ChannelConfTypeDef *);
HAL_StatusTypeDef HAL_ADC_Start(ADC_HandleTypeDef *);
HAL_StatusTypeDef HAL_ADC_PollForConversion(ADC_HandleTypeDef *, uint32_t);
uint32_t HAL_ADC_GetValue(ADC_HandleTypeDef *);
HAL_StatusTypeDef HAL_ADC_Stop(ADC_HandleTypeDef *);
HAL_StatusTypeDef HAL_TIM_PWM_Init(TIM_HandleTypeDef *);
HAL_StatusTypeDef HAL_TIM_PWM_ConfigChannel(TIM_HandleTypeDef *,
                                            TIM_OC_InitTypeDef *, uint32_t);
HAL_StatusTypeDef HAL_TIM_PWM_Start(TIM_HandleTypeDef *, uint32_t);
HAL_StatusTypeDef HAL_TIM_PWM_Stop(TIM_HandleTypeDef *, uint32_t);
void analog_set_compare(TIM_HandleTypeDef *, uint32_t, uint32_t);
#define __HAL_TIM_SET_COMPARE(h, c, v) analog_set_compare(h, c, v)
#endif
#endif
