#include "board_config.h"
#include "nilframework_analog.h"
#define APP_ADC_PIN (HEX_BOARD_GPIO_COUNT == 48 ? 40 : 26)
_Static_assert((HEX_BOARD_ALLOWED_PINS & (UINT64_C(1) << APP_ADC_PIN)) != 0,
               "ADC pin is not allowed by the selected board profile");
_Static_assert((HEX_BOARD_ALLOWED_PINS & (UINT64_C(1) << 2)) != 0,
               "PWM pin is not allowed by the selected board profile");
/* Application requirements, not universal board aliases. Never flashed by
   tests. ADC0: GPIO40 on RP2350B/QFN80, GPIO26 on RP2350A/QFN60. PWM: GPIO2. */
static const HexAdcRoute inputs[] = {
    {.pin = APP_ADC_PIN, .unit = 0, .channel = 0}};
static const HexPwmRoute outputs[] = {
    {.pin = 2, .chip = 1, .channel = 0, .hardware_channel = 0}};
const HexAnalogConfig hex_board_analog_config = {.version = 1,
                                                 .adc = inputs,
                                                 .adc_count = 1,
                                                 .pwm = outputs,
                                                 .pwm_count = 1,
                                                 .timeout_ms = 10};
