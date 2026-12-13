/* Deterministic CPU-model time only. The project refuses physical targets. */
#include <stdint.h>
static int64_t ticks;
int64_t hex_clock_ticks(void){return ticks;}
int32_t hex_thread_sleep_ms(int32_t milliseconds){if(milliseconds<0)return -1;ticks+=(int64_t)milliseconds*10000;return 0;}
int32_t hex_gpio_irq_poll_timed(int32_t *pin,int32_t *edge,int32_t *generation,int64_t *timestamp){(void)pin;(void)edge;(void)generation;(void)timestamp;return 0;}
int32_t hex_gpio_count(void){return 48;}
int32_t hex_gpio_close(int32_t pin){(void)pin;return -1;}
