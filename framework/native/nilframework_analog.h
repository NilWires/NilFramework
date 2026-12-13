#ifndef NILFRAMEWORK_ANALOG_H
#define NILFRAMEWORK_ANALOG_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
enum {
  HEX_ANALOG_ARGUMENT = -2,
  HEX_ANALOG_BUSY = -3,
  HEX_ANALOG_HANDLE = -4,
  HEX_ANALOG_UNSUPPORTED = -6,
  HEX_ANALOG_TIMEOUT = -7,
  HEX_ANALOG_IO = -8,
  HEX_ANALOG_LIMIT = -9,
  HEX_ANALOG_CLEANUP = -11
};
/* Additive platform API; no change to runtime ABI or existing board structs.
 * Descriptors are copied at init. ADC logical numbers are array indices.
 * All calls: serialized owner task, never ISR. Pins must be board-allowed.
 * SDK handles/clocks/MSP referenced by descriptors are board-owned/exclusive.
 */
typedef struct {
  int pin, unit, channel;
  void *instance;
} HexAdcRoute;
typedef struct {
  int pin, chip, channel;
  uint32_t hardware_channel;
  void *instance;
  uint32_t clock_hz, alternate;
} HexPwmRoute;
typedef struct {
  uint32_t version;
  const HexAdcRoute *adc;
  int adc_count;
  const HexPwmRoute *pwm;
  int pwm_count;
  uint32_t timeout_ms;
} HexAnalogConfig;
int hex_analog_init(const HexAnalogConfig *config);
int hex_analog_deinit(void);
int hex_analog_recover(void); /* Retry SDK cleanup of failed opens; pins stay
                                 held until success. */
#if defined(NILFRAMEWORK_ESP32)
int32_t hex_esp32_analog_function(int32_t function,int32_t pin,int32_t write);
#endif
int32_t hex_adc_info(int32_t field);
int32_t hex_adc_open(int32_t channel);
int32_t hex_adc_read(int32_t handle);
int32_t hex_adc_close(int32_t handle);
int32_t hex_pwm_open(int32_t chip, int32_t channel, int32_t pin,
                     int32_t frequency, int32_t duty, int32_t *actual);
int32_t hex_pwm_frequency(int32_t handle, int32_t frequency);
int32_t hex_pwm_duty(int32_t handle, int32_t duty);
int32_t hex_pwm_run(int32_t handle, int32_t running);
int32_t hex_pwm_close(int32_t handle);
/* Controller enumeration follows explicitly configured logical chip IDs.
   info(index,0)=chip ID, info(index,1)=configured pin count; end=-13.
   prepare configures a timer only. Changing frequency with open outputs is
   rejected unless it already matches; BSP owns timers/clocks exclusively. */
int32_t hex_pwm_controller_info(int32_t index,int32_t field);
int32_t hex_pwm_controller_prepare(int32_t chip,int32_t frequency);
int32_t hex_pwm_controller_open(int32_t chip,int32_t pin,int32_t frequency,int32_t duty,int32_t *actual);
#ifdef __cplusplus
}
#endif
#endif
