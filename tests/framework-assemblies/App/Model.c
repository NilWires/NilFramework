#include <stdint.h>
int64_t hex_clock_ticks(void) { return 1000000; }
int32_t hex_gpio_count(void) {return 48;}
/* No GPIO device is opened by this test. A close would indicate a bug. */
int32_t hex_gpio_close(int32_t pin) {(void)pin; __builtin_trap();}
int32_t hex_gpio_irq_poll(int32_t *pin,int32_t *edge,int32_t *generation) {(void)pin;(void)edge;(void)generation;return 0;}
int32_t hex_gpio_irq_poll_timed(int32_t *pin,int32_t *edge,int32_t *generation,int64_t *timestamp) {(void)timestamp;return hex_gpio_irq_poll(pin,edge,generation);}
int32_t hex_gpio_irq_dropped(void) {return 0;}
