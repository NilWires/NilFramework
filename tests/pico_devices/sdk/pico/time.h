#ifndef MOCK_PICO_TIME_H
#define MOCK_PICO_TIME_H
#include "pico/platform.h"
typedef struct absolute_time_t
{
    uint64_t value;
} absolute_time_t;
absolute_time_t make_timeout_time_us(uint64_t us);
bool time_reached(absolute_time_t time);
uint64_t time_us_64(void);
void sleep_ms(uint32_t milliseconds);
#endif
