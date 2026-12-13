#ifndef NILFRAMEWORK_SYSTEM_H
#define NILFRAMEWORK_SYSTEM_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
/* Optional singleton platform service; no HaContext or existing board ABI
   change. Board owns state for the lifetime of the boot. Calls require the
   owner context. Watchdogs may be irreversible: there is deliberately no
   generic disable API. */
enum { HX_SYS_CLOCK = 1, HX_SYS_WATCHDOG = 2, HX_SYS_REBOOT = 4 };
enum {
  HX_RESET_UNKNOWN = 0,
  HX_RESET_POWER_ON = 1,
  HX_RESET_EXTERNAL = 2,
  HX_RESET_SOFTWARE = 4,
  HX_RESET_WATCHDOG = 8,
  HX_RESET_BROWNOUT = 16,
  HX_RESET_FAULT = 32,
  HX_RESET_SLEEP = 64
};
enum { SX_ARGUMENT = -2, SX_BUSY = -3, SX_UNSUPPORTED = -6, SX_IO = -8 };
typedef struct {
  int (*owner)(void *);
  int (*clock_read)(void *, int64_t *);
  int (*clock_write)(void *, int64_t);
  int (*watchdog_validate)(void *, int, int);
  int (*watchdog_start)(void *, int, int);
  int (*watchdog_feed)(void *);
  int (*reset_reason)(void *);
  void (*reboot)(void *);
} HexSystemOps;
typedef struct {
  uint32_t version;
  const HexSystemOps *ops;
  void *state;
} HexSystemConfig;
int hex_system_init(const HexSystemConfig *);
int32_t hex_system_capabilities(void);
int32_t hex_system_clock_get(int64_t *);
int32_t hex_system_clock_set(int64_t);
int32_t hex_system_watchdog_start(int32_t milliseconds, int32_t pause_debug);
int32_t hex_system_watchdog_feed(void);
int32_t hex_system_watchdog_state(
    void); /* 0 disabled, 1 enabled, 2 may be enabled after failure */
int32_t hex_system_reset_reason(void);
int32_t hex_system_reboot(void); /* successful hardware reboot never returns */
int hex_system_date(int64_t ticks, int *year, int *month, int *day, int *hour,
                    int *minute, int *second);
int64_t hex_system_ticks(int year, int month, int day, int hour, int minute,
                         int second);
int hex_rp2354_system_init(int existing_clock_valid);
int hex_esp32_system_init(int existing_clock_valid);
int hex_stm32_system_init(void *rtc, void *iwdg, int backup_register);
#ifdef __cplusplus
}
#endif
#endif
