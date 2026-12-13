#ifndef MOCK_PICO_PLATFORM_H
#define MOCK_PICO_PLATFORM_H
#include <stdbool.h>
#include <stdint.h>
#include <stddef.h>
typedef unsigned int uint;
#ifndef NUM_BANK0_GPIOS
#define NUM_BANK0_GPIOS 30
#endif
uint get_core_num(void);
uint __get_current_exception(void);
void tight_loop_contents(void);
#endif
