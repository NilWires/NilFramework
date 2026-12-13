#ifndef NILFRAMEWORK_PORT_H
#define NILFRAMEWORK_PORT_H
#include "nilframework_devices.h"
#include "nilframework_platform.h"
#include <stddef.h>
#define HX_PINS 256
#define HX_BUSES 2
#define HX_DEVICES 8
enum {
  HX_ARGUMENT = -2,
  HX_BUSY = -3,
  HX_HANDLE = -4,
  HX_UNSUPPORTED = -6,
  HX_TIMEOUT = -7,
  HX_IO = -8,
  HX_LIMIT = -9,
  HX_CLEANUP = -11,
  HX_SPI_DUPLICATE = -12 /* Same live bus/chip-select pair; not generic busy. */
};
/* Board-owned descriptors must outlive init/deinit. No default pin assignment.
   Single serialized application task; never call from ISR or a concurrent task.
   SDK clients must not use peripherals/pins owned by this adapter. */
typedef struct {
  int sck, mosi, miso;
  void *instance;
  uint32_t peripheral_hz;
} HxSpiBus;
typedef struct {
  int sda, scl;
  void *instance;
  int speed;
} HxI2cBus;
typedef struct {
  int pin_count;
  uint32_t allowed[8];
  HxSpiBus spi[HX_BUSES];
  HxI2cBus i2c[HX_BUSES];
  uint32_t timeout_ms;
  void *ports[16];
} HxPortConfig;
int hex_port_init(const HxPortConfig *config);
int hex_port_deinit(void);
#if defined(NILFRAMEWORK_ESP32)
int32_t hex_esp32_bus_function(int32_t function,int32_t pin,int32_t write);
int hex_port_i2c_slave_claim(int public_bus,int *slot,int *sda,int *scl);
void hex_port_i2c_slave_release(int slot);
#endif
#if defined(NILFRAMEWORK_BOARD_BUS_MAP)
/* Optional board boundary: public SDK bus IDs are separate from the two
   compact descriptor slots. Existing configurations retain direct indexing. */
int hex_board_spi_slot(int public_bus);
int hex_board_i2c_slot(int public_bus);
#endif
/* Internal SDK boundary. Pointers are borrowed for the duration of the call. */
int hx_gpio_supported(const HxPortConfig *, int, int);
int hx_gpio_mode(const HxPortConfig *, int, int);
int hx_gpio_close(const HxPortConfig *, int);
int hx_gpio_read(const HxPortConfig *, int);
int hx_gpio_write(const HxPortConfig *, int, int);
int hx_spi_open(const HxPortConfig *, int, int, int, int, int, int, int,
                void **);
int hx_spi_info(const HxPortConfig *,int bus,int field);
int hx_spi_close(const HxPortConfig *, int, void *, int);
int hx_spi_transfer(const HxPortConfig *, void *, const void *, void *, int,
                    int, int);
int hx_i2c_open(const HxPortConfig *, int, int, int, void **);
int hx_i2c_close(const HxPortConfig *, int, void *, int);
int hx_i2c_transfer(const HxPortConfig *, void *, int, const uint8_t *, int,
                    uint8_t *, int, int, int *);
int hx_port_cleanup(void);
/* Internal async SDK contract: start retains only staging storage, poll
   0=pending, 1=quiescent (no DMA/worker/ISR can touch storage); cancel is a
   request only. */
int hx_async_start(const HxPortConfig *, void *, int, int, const void *, int,
                   void *, int, int, int, void **);
int hx_async_poll(void *, int *, int *);
/* Read completed staging immediately after terminal poll, before another start.
 */
void hx_async_read(void *, void *, int);
int hx_async_cancel(void *);
uintptr_t hx_irq_lock(int isr);
void hx_irq_unlock(uintptr_t, int isr);
int hx_gpio_irq(const HxPortConfig *, int, int, int);
void hex_port_gpio_edge(int pin, int level);
#if defined(NILFRAMEWORK_STM32)
void hex_stm32_gpio_exti(uint16_t mask);
#endif
int hex_port_spi_start(int, const void *, int, int, void *, int, int, int, int);
int hex_port_i2c_start(int, const uint8_t *, int, int, uint8_t *, int, int,
                       int);
typedef struct {
  int state, result, transferred;
} HxAsyncResult;
int hex_port_async_poll(int, HxAsyncResult *);
int hex_port_async_cancel(int);
int hex_port_async_release(int);
#endif
