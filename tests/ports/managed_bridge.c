#include "nilframework_port_async_managed.h"
#include "nilframework_runtime.h"
#include "sdk_model.h"
#include <stdalign.h>
static alignas(max_align_t) uint8_t arena[16384];
static HaContext context;
static SPI_HandleTypeDef spi;
static I2C_HandleTypeDef i2c;
static GPIO_TypeDef gpio;
HaContext *port_test_boot(void) {
  model_dma_setup(&spi, &i2c);
  HxPortConfig c = {.pin_count = 32, .allowed = {UINT32_MAX}, .timeout_ms = 10};
  c.ports[0] = c.ports[1] = &gpio;
  c.spi[0] = (HxSpiBus){.sck = 4,
                        .mosi = 5,
                        .miso = 6,
                        .instance = &spi,
                        .peripheral_hz = 16000000};
  c.spi[1] = (HxSpiBus){.sck = -1, .mosi = -1, .miso = -1};
  c.i2c[0] = (HxI2cBus){.sda = 8, .scl = 9, .instance = &i2c, .speed = 1};
  c.i2c[1] = (HxI2cBus){.sda = -1, .scl = -1};
  if (hex_port_init(&c) ||
      ha_context_init(&context, arena, sizeof(arena)) != HA_OK)
    return NULL;
  if (hex_port_async_bind(&context))
    return NULL;
  context.stress_gc = 1;
  return &context;
}
int port_test_finish(void) {
  if (context.pending_exception || context.roots || context.handles ||
      context.value_roots || context.eh_frames)
    return -1;
  if (hex_port_async_unbind())
    return -2;
  return hex_port_deinit();
}

int hex_test_step(void) {
  model_step();
  return 0;
}
int hex_test_edge(int p, int level) {
  model_gpio_raise(p, level);
  return 0;
}

int hex_test_collect(void) { return (int)ha_collect(&context); }
