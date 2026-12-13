#include <stdint.h>
static int calls,last,fail;
static int64_t ticks;
void sleep_model_reset(void){calls=last=fail=0;ticks=0;}
void sleep_model_fail(void){fail=1;}
int sleep_model_calls(void){return calls;}
int sleep_model_last(void){return last;}
int32_t hex_thread_sleep_ms(int32_t ms){calls++;last=ms;if(fail){fail=0;return -8;}ticks+=(int64_t)ms*10000;return 0;}
int64_t hex_clock_ticks(void){return ticks;}
int32_t hex_gpio_irq_poll_timed(int32_t*p,int32_t*e,int32_t*g,int64_t*t){(void)p;(void)e;(void)g;(void)t;return 0;}
int32_t hex_gpio_irq_dropped(void){return 0;}
int32_t hex_gpio_count(void){return 48;}
int32_t hex_gpio_close(int32_t p){(void)p;return -4;}
