#ifndef NILFRAMEWORK_ANALOG_INTERNAL_H
#define NILFRAMEWORK_ANALOG_INTERNAL_H
#include "nilframework_analog.h"
#include <stddef.h>
enum {
  AX_ARGUMENT = -2,
  AX_BUSY = -3,
  AX_HANDLE = -4,
  AX_UNSUPPORTED = -6,
  AX_TIMEOUT = -7,
  AX_IO = -8,
  AX_LIMIT = -9,
  AX_CLEANUP = -11
};
/* Private SDK state per slot; contains no managed pointer. */
typedef struct {
  void *native;
  uint32_t period, divider;
  int active, configured;
} HexAnalogState;
int hex_devices_epoch(void);
int hex_devices_pin_allowed(int pin);
int hex_devices_pin_busy(int pin);
int hex_devices_claim_analog(int pin);
void hex_devices_release_analog(int pin);
int hx_adc_validate(const HexAdcRoute *);
int hx_adc_same_unit(const HexAdcRoute *, const HexAdcRoute *);
int hx_adc_open(const HexAdcRoute *, HexAnalogState *);
int hx_adc_read(const HexAdcRoute *, HexAnalogState *, uint32_t timeout_ms);
int hx_adc_close(const HexAdcRoute *, HexAnalogState *);
int hx_pwm_validate(const HexPwmRoute *);
int hx_pwm_same_timer(const HexPwmRoute *, const HexPwmRoute *);
int hx_pwm_same_output(const HexPwmRoute *, const HexPwmRoute *);
/* Configure only the timer, without acquiring/routing any GPIO output. */
int hx_pwm_prepare(const HexPwmRoute *, int frequency);
int hx_pwm_open(const HexPwmRoute *, HexAnalogState *, int frequency, int duty,
                int first);
int hx_pwm_frequency(const HexPwmRoute *, HexAnalogState *, int frequency,
                     int duty, int running);
int hx_pwm_duty(const HexPwmRoute *, HexAnalogState *, int duty, int running);
int hx_pwm_run(const HexPwmRoute *, HexAnalogState *, int running, int duty,
               int other_running);
int hx_pwm_close(const HexPwmRoute *, HexAnalogState *, int other_running);
#endif
