#ifndef MOCK_GPIO_H
#define MOCK_GPIO_H
#include "pico/platform.h"
enum
{
    GPIO_IN = 0,
    GPIO_OUT = 1,
    GPIO_FUNC_SPI = 1,
    GPIO_FUNC_I2C = 3,
    GPIO_FUNC_SIO = 5,
    GPIO_FUNC_NULL = 31
};
void gpio_init(uint pin);
void gpio_deinit(uint pin);
void gpio_set_dir(uint pin, bool output);
void gpio_set_pulls(uint pin, bool up, bool down);
void gpio_disable_pulls(uint pin);
void gpio_put(uint pin, bool value);
bool gpio_get(uint pin);
void gpio_set_function(uint pin, int function);
enum { GPIO_IRQ_EDGE_FALL=4, GPIO_IRQ_EDGE_RISE=8 };
typedef void (*gpio_irq_callback_t)(uint,uint32_t);
void gpio_set_irq_enabled(uint pin,uint32_t events,bool enabled);
void gpio_set_irq_enabled_with_callback(uint pin,uint32_t events,bool enabled,gpio_irq_callback_t callback);
#endif
