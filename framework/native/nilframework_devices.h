#ifndef NILFRAMEWORK_DEVICES_H
#define NILFRAMEWORK_DEVICES_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
/* Synchronous C ABI. No GC/reentry; pointers are borrowed until return.
 * Open returns a nonnegative opaque handle or a negative adapter error.
 * Close is called once after successful open. Transfer counts are elements,
 * offsets are elements, bits is 8/16; SPI operation 0/1/2 = write/read/full duplex.
 * I2C operation 2 must be one atomic write/repeated-start/read transaction. */
int32_t hex_delay_microseconds(int32_t microseconds,int32_t allow_thread_yield);
int32_t hex_gpio_count(void);
int32_t hex_gpio_supported(int32_t pin,int32_t mode);
int32_t hex_gpio_open(int32_t pin,int32_t mode);
int32_t hex_gpio_close(int32_t pin);
int32_t hex_gpio_read(int32_t pin);
int32_t hex_gpio_write(int32_t pin,int32_t value);
int32_t hex_gpio_mode(int32_t pin,int32_t mode);
int32_t hex_spi_open(int32_t bus,int32_t cs,int32_t clock,int32_t mode,int32_t flow,int32_t bits,int32_t active,int32_t configuration);
/* Additive board capability query: field 0=min, 1=max SCK Hz. No allocation,
 * pin acquisition or controller mutation; returns a negative adapter error. */
int32_t hex_spi_info(int32_t bus,int32_t field);
int32_t hex_spi_close(int32_t handle);
int32_t hex_spi_transfer(int32_t handle,const void *write,int32_t write_offset,int32_t write_count,void *read,int32_t read_offset,int32_t read_count,int32_t operation,int32_t bits);
int32_t hex_i2c_open(int32_t bus,int32_t address,int32_t speed);
int32_t hex_i2c_close(int32_t handle);
/* Returns I2cTransferStatus (0..4); always initializes transferred, including
 * NACK/timeout/partial completion. Negative return means adapter contract error. */
int32_t hex_i2c_transfer(int32_t handle,const uint8_t *write,int32_t write_offset,int32_t write_count,uint8_t *read,int32_t read_offset,int32_t read_count,int32_t operation,int32_t *transferred);
/* IRQ queue ABI: core 0/main-context calls; positive configure generation;
   poll returns 0 empty/1 event/negative error. Edges: rising=1, falling=2. */
int32_t hex_gpio_irq_configure(int32_t pin,int32_t events);
int32_t hex_gpio_irq_poll(int32_t *pin,int32_t *edge,int32_t *generation);
/* Additive platform API. Existing poll ABI and runtime ABI remain unchanged. */
int32_t hex_gpio_irq_poll_timed(int32_t *pin,int32_t *edge,int32_t *generation,int64_t *timestamp);
int32_t hex_gpio_irq_dropped(void);
int64_t hex_clock_ticks(void);
/* Finite synchronous wait; SDK tasks may yield, managed callbacks do not run.
   Thread-context only. Does not create managed threads or change runtime ABI. */
int32_t hex_thread_sleep_ms(int32_t milliseconds);

#ifdef __cplusplus
}
#endif
#endif
