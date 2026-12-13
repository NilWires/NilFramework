#include "pico/platform.h"
enum
{
    clk_peri,
    clk_sys
};
uint32_t clock_get_hz(int clock);
