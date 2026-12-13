#include <stdbool.h>
#include "nilframework_esp32_sleep.h"
#include "esp_sleep.h"
int32_t hex_esp32_sleep_timer(uint64_t microseconds){return esp_sleep_enable_timer_wakeup(microseconds);}
int32_t hex_esp32_sleep_cause(void){return (int32_t)esp_sleep_get_wakeup_cause();}
int32_t hex_esp32_sleep_light(void){return esp_light_sleep_start();}
void hex_esp32_sleep_deep(void){esp_deep_sleep_start();}
