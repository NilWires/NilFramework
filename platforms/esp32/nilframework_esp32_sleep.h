#ifndef NILFRAMEWORK_ESP32_SLEEP_H
#define NILFRAMEWORK_ESP32_SLEEP_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
/* Raw ESP-IDF status values; no remapping to the device-core negative errors.
   Deep sleep does not return on the SDK. No implicit peripheral shutdown. */
int32_t hex_esp32_sleep_timer(uint64_t microseconds);
int32_t hex_esp32_sleep_cause(void);
int32_t hex_esp32_sleep_light(void);
void hex_esp32_sleep_deep(void);
#ifdef __cplusplus
}
#endif
#endif
