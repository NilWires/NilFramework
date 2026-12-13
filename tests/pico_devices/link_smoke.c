#include "nilframework_system.h"
#include "nilframework_settings.h"
#include "nilframework_fault.h"
#include "nilframework_uart.h"
#include "nilframework_rp2354_devices.h"
#include "nilframework_analog.h"
#include "nilframework_rp2354_async_managed.h"
#include "nilframework_callback_queue.h"
#include <stdint.h>
static volatile uintptr_t api_address;
/* Link check only: no adapter initialization, pin setup or transfer is executed. */
int main(void)
{
    api_address=(uintptr_t)&hex_system_init;
    api_address=(uintptr_t)&hex_system_capabilities;
    api_address=(uintptr_t)&hex_system_clock_get;
    api_address=(uintptr_t)&hex_system_clock_set;
    api_address=(uintptr_t)&hex_system_watchdog_start;
    api_address=(uintptr_t)&hex_system_watchdog_feed;
    api_address=(uintptr_t)&hex_system_watchdog_state;
    api_address=(uintptr_t)&hex_system_reset_reason;
    api_address=(uintptr_t)&hex_system_reboot;
    api_address=(uintptr_t)&hex_rp2354_system_init;
    api_address=(uintptr_t)&hex_settings_init;
    api_address=(uintptr_t)&hex_settings_open;
    api_address=(uintptr_t)&hex_settings_close;
    api_address=(uintptr_t)&hex_settings_length;
    api_address=(uintptr_t)&hex_settings_read;
    api_address=(uintptr_t)&hex_settings_write;
    api_address=(uintptr_t)&hex_settings_delete;
    api_address=(uintptr_t)&hex_rp2354_settings_init;
    api_address=(uintptr_t)&hex_fault_note;
    api_address=(uintptr_t)&hex_fault_read;
    api_address=(uintptr_t)&hex_fault_clear;
    api_address=(uintptr_t)&hex_uart_init;
    api_address=(uintptr_t)&hex_uart_deinit;
    api_address=(uintptr_t)&hex_uart_recover;
    api_address=(uintptr_t)&hex_uart_count;
    api_address=(uintptr_t)&hex_uart_validate;
    api_address=(uintptr_t)&hex_uart_open;
    api_address=(uintptr_t)&hex_uart_configure;
    api_address=(uintptr_t)&hex_uart_close;
    api_address=(uintptr_t)&hex_uart_read;
    api_address=(uintptr_t)&hex_uart_peek;
    api_address=(uintptr_t)&hex_uart_consume;
    api_address=(uintptr_t)&hex_uart_write;
    api_address=(uintptr_t)&hex_uart_status;
    api_address=(uintptr_t)&hex_uart_events;
    api_address=(uintptr_t)&hex_uart_control;
    api_address=(uintptr_t)&hex_uart_wait;
    api_address=(uintptr_t)&hex_uart_rx;
    api_address=(uintptr_t)&hex_analog_init;
    api_address=(uintptr_t)&hex_analog_deinit;
    api_address=(uintptr_t)&hex_analog_recover;
    api_address=(uintptr_t)&hex_adc_info;
    api_address=(uintptr_t)&hex_adc_open;
    api_address=(uintptr_t)&hex_adc_read;
    api_address=(uintptr_t)&hex_adc_close;
    api_address=(uintptr_t)&hex_pwm_open;
    api_address=(uintptr_t)&hex_pwm_frequency;
    api_address=(uintptr_t)&hex_pwm_duty;
    api_address=(uintptr_t)&hex_pwm_run;
    api_address=(uintptr_t)&hex_pwm_close;
    api_address = (uintptr_t)&ha_callback_queue_init;
    api_address = (uintptr_t)&ha_callback_queue_post;
    api_address = (uintptr_t)&ha_callback_queue_dispatch_ex;
    api_address = (uintptr_t)&ha_callback_queue_clear_ex;
    api_address = (uintptr_t)&ha_callback_queue_deinit;
    api_address = (uintptr_t)&ha_callback_queue_stats;
    api_address = (uintptr_t)&hex_rp2354_devices_init;
    api_address = (uintptr_t)&hex_rp2354_devices_deinit;
    api_address = (uintptr_t)&hex_delay_microseconds;
    api_address = (uintptr_t)&hex_thread_sleep_ms;
    api_address = (uintptr_t)&ha_math_round;
    api_address = (uintptr_t)&ha_uint64_string;
    api_address = (uintptr_t)&ha_delegate_new;
    api_address = (uintptr_t)&ha_delegate_invoke0;
    api_address = (uintptr_t)&ha_numeric_abi_1;
    api_address = (uintptr_t)&ha_debug_exception;
    api_address = (uintptr_t)&hex_gpio_irq_configure;
    api_address = (uintptr_t)&hex_gpio_irq_poll;
    api_address = (uintptr_t)&hex_gpio_irq_poll_timed;
    api_address = (uintptr_t)&hex_gpio_irq_dropped;
    api_address = (uintptr_t)&hex_clock_ticks;
    api_address = (uintptr_t)&ha_delegate_invoke1;
    api_address = (uintptr_t)&ha_delegate_invoke2;
    api_address = (uintptr_t)&ha_delegate_combine;
    api_address = (uintptr_t)&ha_delegate_remove;
    api_address = (uintptr_t)&ha_delegate_equal;
    api_address = (uintptr_t)&hex_gpio_count;
    api_address = (uintptr_t)&hex_gpio_supported;
    api_address = (uintptr_t)&hex_gpio_open;
    api_address = (uintptr_t)&hex_gpio_close;
    api_address = (uintptr_t)&hex_gpio_read;
    api_address = (uintptr_t)&hex_gpio_write;
    api_address = (uintptr_t)&hex_gpio_mode;
    api_address = (uintptr_t)&hex_spi_open;
    api_address = (uintptr_t)&hex_spi_close;
    api_address = (uintptr_t)&hex_spi_transfer;
    api_address = (uintptr_t)&hex_i2c_open;
    api_address = (uintptr_t)&hex_i2c_close;
    api_address = (uintptr_t)&hex_i2c_transfer;
    api_address = (uintptr_t)&hex_rp2354_spi_start;
    api_address = (uintptr_t)&hex_rp2354_i2c_start;
    api_address = (uintptr_t)&hex_rp2354_async_poll;
    api_address = (uintptr_t)&hex_rp2354_async_cancel;
    api_address = (uintptr_t)&hex_rp2354_async_release;
    api_address = (uintptr_t)&hex_rp2354_async_bind;
    api_address = (uintptr_t)&hex_rp2354_async_unbind;
    api_address = (uintptr_t)&hex_managed_spi_start;
    api_address = (uintptr_t)&hex_managed_i2c_start;
    api_address = (uintptr_t)&hex_managed_async_poll;
    api_address = (uintptr_t)&hex_managed_async_cancel;
    api_address = (uintptr_t)&hex_managed_async_release;
    return 0;
}
