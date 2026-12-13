#ifndef NILFRAMEWORK_PULSE_H
#define NILFRAMEWORK_PULSE_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
typedef struct {int64_t count,ticks;} HexPulseSnapshot;
/* Optional serialized-owner service v1, <=8 counters, copied operations.
   BSP owns and must arbitrate pin/peripheral leases with other SDK clients.
   Read must produce a coherent signed 64-bit count, including pending hardware
   overflow, and monotonic boot-relative ticks (100ns); never retain GC pointers.
   Reset returns the pre-reset count and clears it atomically, NOT the timestamp.
   Polarity: Both=0, Falling=1, Rising=2. Filter: raw NF 0..1023 clock-cycle value,
   not a universal microsecond setting. BSP maps it to its actual hardware clock.
   Partial open returns any acquired handle; failed close retains ownership.
   Start/stop/reset failures may leave hardware indeterminate: core blocks further
   operations until close. No automatic GPIO/PCNT/timer provider is installed. */
typedef struct {int capacity;int (*open)(int a,int b,uintptr_t *);int (*start)(uintptr_t,int polarity,int filter);int (*stop)(uintptr_t);int (*read)(uintptr_t,int reset,HexPulseSnapshot*);int (*close)(uintptr_t);} HexPulseOps;
int hex_pulse_init(uint32_t version,const HexPulseOps *);
int32_t hex_pulse_open(int32_t a,int32_t b);
int32_t hex_pulse_state(int32_t token);
int32_t hex_pulse_start(int32_t token,int32_t polarity,int32_t filter);
int32_t hex_pulse_stop(int32_t token);
int32_t hex_pulse_read(int32_t token,int32_t reset,int64_t *count,int64_t *ticks);
int32_t hex_pulse_close(int32_t token);
/* Additive borrowed-input capability. Existing HexPulseOps is unchanged.
   The callback validates a live input GPIO lease without releasing/reconfiguring
   it, and returns the same handle kind used by HexPulseOps start/read/close.
   Close releases only counter resources, never the owner's GPIO lease. */
typedef struct {int (*open)(int pin,uintptr_t *handle);} HexPulseGpioOps;
int hex_pulse_gpio_init(uint32_t version,const HexPulseGpioOps *);
int32_t hex_pulse_open_gpio(int32_t pin);
/* Recover only quarantined partial borrowed opens. Live owned counters are busy. */
int32_t hex_pulse_gpio_recover(int32_t pin);
/* Port/Pico provider helpers: transition a live input GPIO to borrowed-read-only
   ownership. No new pin storage or SDK configuration is acquired. The BSP must
   release this transition only after its counter hardware has stopped. */
int hex_devices_borrow_gpio_input(int pin);
int hex_devices_release_gpio_input(int pin);
#ifdef __cplusplus
}
#endif
#endif
