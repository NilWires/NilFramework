#include "nilframework_port.h"
#include "sdk_model.h"
#define CHECK(x)                                                               \
  do {                                                                         \
    if (!(x))                                                                  \
      return __LINE__;                                                         \
  } while (0)
int run_async_contracts(void) {
  HxPortConfig c = {.pin_count = 32, .allowed = {UINT32_MAX}, .timeout_ms = 10};
  SPI_HandleTypeDef spi = {0};
  I2C_HandleTypeDef i2c = {0};
  GPIO_TypeDef gpio = {0};
  model_dma_setup(&spi, &i2c);
  c.ports[0] = c.ports[1] = &gpio;
  c.spi[0] = (HxSpiBus){.sck = 4,
                        .mosi = 5,
                        .miso = 6,
                        .instance = &spi,
                        .peripheral_hz = 16000000};
  c.spi[1] = (HxSpiBus){.sck = -1, .mosi = -1, .miso = -1};
  c.i2c[0] = (HxI2cBus){.sda = 8, .scl = 9, .instance = &i2c, .speed = 1};
  c.i2c[1] = (HxI2cBus){.sda = -1, .scl = -1};
  CHECK(hex_port_init(&c) == 0);
  CHECK(hex_gpio_open(2, 0) == 0);
  int gen = hex_gpio_irq_configure(2, 3);
  CHECK(gen > 0);
  model_gpio_raise(2, 1);
  int p = -1, edge = -1, g = -1;
  CHECK(hex_gpio_irq_poll(&p, &edge, &g) == 1 && p == 2 && edge == 1 &&
        g == gen);
  model_gpio_raise(2, 0);
  CHECK(hex_gpio_irq_poll(&p, &edge, &g) == 1 && edge == 2);
  int64_t timestamp=-1,before_capture=hex_clock_ticks();
  model_gpio_raise(2,1);
  int64_t after_capture=hex_clock_ticks();
  CHECK(hex_gpio_irq_poll_timed(&p,&edge,&g,&timestamp)==1 && edge==1 && timestamp>=before_capture && timestamp<=after_capture);
  CHECK(hex_gpio_irq_poll_timed(&p,&edge,&g,NULL)==HX_ARGUMENT);
  model_gpio_raise(2, 1);
  gen = hex_gpio_irq_configure(2, 1);
  CHECK(gen > 0);
  CHECK(hex_gpio_irq_poll(&p, &edge, &g) == 0);
  model_gpio_raise(2, 0);
  CHECK(hex_gpio_irq_poll(&p, &edge, &g) == 0);
  /* A pulse shorter than the handler latency still reports the edge that the
     single-edge hardware trigger latched, not the level sampled afterwards. */
  model_gpio_pulse(2, 1);
  CHECK(hex_gpio_irq_poll(&p, &edge, &g) == 1 && p == 2 && edge == 1 && g == gen);
  CHECK(hex_gpio_irq_poll(&p, &edge, &g) == 0 && hex_gpio_irq_dropped() == 0);
  gen = hex_gpio_irq_configure(2, 2);
  CHECK(gen > 0);
  model_gpio_raise(2, 1);
  CHECK(hex_gpio_irq_poll(&p, &edge, &g) == 0);
  model_gpio_pulse(2, 0);
  CHECK(hex_gpio_irq_poll(&p, &edge, &g) == 1 && edge == 2 && g == gen);
  gen = hex_gpio_irq_configure(2, 1);
  CHECK(gen > 0);
#if defined(NILFRAMEWORK_STM32)
  CHECK(hex_gpio_open(18, 0) == 0);
  CHECK(hex_gpio_irq_configure(18, 1) == HX_BUSY);
  CHECK(hex_gpio_close(18) == 0);
#endif
  int before = hex_gpio_irq_dropped();
  for (int j = 0; j < 40; j++)
    model_gpio_raise(2, 1);
  CHECK(hex_gpio_irq_dropped() == before + 8);
  for (int j = 0; j < 32; j++)
    CHECK(hex_gpio_irq_poll(&p, &edge, &g) == 1);
  CHECK(hex_gpio_irq_poll(&p, &edge, &g) == 0);
  model_gpio_raise(2, 1);
  CHECK(hex_gpio_close(2) == 0);
  CHECK(hex_gpio_irq_poll(&p, &edge, &g) == 0);
  int s = hex_spi_open(0, 7, 1000000, 0, 0, 8, 0, 0);
  CHECK(s > 0);
  uint8_t tx[4] = {1, 2, 3, 4}, rx[4] = {99, 99, 99, 99};
  int t = hex_port_spi_start(s, tx, 0, 4, rx, 0, 4, 2, 8);
  CHECK(t > 0);
  HxAsyncResult r;
  CHECK(hex_port_async_poll(t, &r) == 0 && r.state == 0 && rx[0] == 99);
  CHECK(hex_spi_close(s) == HX_BUSY);
  CHECK(hex_spi_transfer(s, tx, 0, 4, rx, 0, 4, 2, 8) == HX_BUSY);
  CHECK(hex_port_async_release(t) == HX_BUSY);
  model_step();
  CHECK(hex_port_async_poll(t, &r) == 0 && r.state == 1 && r.transferred == 4 &&
        rx[0] == 1 && rx[3] == 4);
  CHECK(hex_port_async_release(t) == 0);
  CHECK(hex_port_async_poll(t, &r) == HX_HANDLE);
  rx[0] = 99;
  t = hex_port_spi_start(s, tx, 0, 4, rx, 0, 4, 2, 8);
  CHECK(t > 0);
  model_hold_abort = 1;
  CHECK(hex_port_async_cancel(t) == 0);
  CHECK(hex_port_async_release(t) == HX_BUSY);
  CHECK(hex_spi_close(s) == HX_BUSY);
  model_hold_abort = 0;
  model_step();
  CHECK(hex_port_async_poll(t, &r) == 0 && r.state == 3 && rx[0] == 99);
  CHECK(hex_port_async_release(t) == 0);
  t = hex_port_spi_start(s, tx, 0, 4, rx, 0, 4, 2, 8);
  CHECK(t > 0);
  model_advance_ms(11);
  CHECK(hex_port_async_poll(t, &r) == 0);
  model_step();
  CHECK(hex_port_async_poll(t, &r) == 0 && r.state == 2 &&
        r.result == HX_TIMEOUT);
  CHECK(hex_port_async_release(t) == 0);
  CHECK(hex_spi_close(s) == 0);
  /* Empty terminal tickets still consume capacity and must be released. */
  s = hex_spi_open(0, 7, 1000000, 0, 0, 16, 0, 0);
  CHECK(s > 0);
  uint16_t words[2] = {0x1234, 0xabcd}, word_rx[2] = {0};
  t = hex_port_spi_start(s, words, 0, 2, word_rx, 0, 2, 2, 16);
  CHECK(t > 0);
  model_step();
  CHECK(hex_port_async_poll(t, &r) == 0 && r.state == 1 &&
        word_rx[0] == 0x1234 && word_rx[1] == 0xabcd && r.transferred == 2);
  CHECK(hex_port_async_release(t) == 0);
  int slots[4];
  for (int j = 0; j < 4; j++) {
    slots[j] = hex_port_spi_start(s, NULL, 0, 0, NULL, 0, 0, 0, 16);
    CHECK(slots[j] > 0);
  }
  CHECK(hex_port_spi_start(s, NULL, 0, 0, NULL, 0, 0, 0, 16) == HX_LIMIT);
  for (int j = 0; j < 4; j++)
    CHECK(hex_port_async_release(slots[j]) == 0);
#if defined(NILFRAMEWORK_STM32)
  model_partial_start = 1;
  model_hold_abort = 1;
  t = hex_port_spi_start(s, words, 0, 2, word_rx, 0, 2, 2, 16);
  CHECK(t > 0);
  CHECK(hex_port_async_poll(t, &r) == 0 && r.state == 0);
  CHECK(hex_spi_close(s) == HX_BUSY);
  model_hold_abort = 0;
  model_step();
  CHECK(hex_port_async_poll(t, &r) == 0 && r.state == 2 && r.result == HX_IO);
  CHECK(hex_port_async_release(t) == 0);
#else
  fail_next = ESP_ERR_TIMEOUT;
  CHECK(hex_port_spi_start(s, words, 0, 2, word_rx, 0, 2, 2, 16) == HX_TIMEOUT);
#endif
  CHECK(hex_spi_close(s) == 0);
  int h = hex_i2c_open(0, 72, 1);
  CHECK(h > 0);
  rx[0] = 99;
  t = hex_port_i2c_start(h, tx, 0, 1, rx, 0, 3, 2);
  CHECK(t > 0);
  CHECK(hex_i2c_close(h) == HX_BUSY);
  CHECK(hex_port_async_poll(t, &r) == 0 && r.state == 0);
  model_step();
  CHECK(hex_port_async_poll(t, &r) == 0);
#if defined(NILFRAMEWORK_STM32)
  CHECK(r.state == 0 && rx[0] == 99);
  model_step();
  CHECK(hex_port_async_poll(t, &r) == 0);
#endif
  CHECK(r.state == 1 && r.result == 1 && r.transferred == 4 && rx[0] == 0x40 &&
        rx[2] == 0x42);
  CHECK(hex_port_async_release(t) == 0);
  /* NACK is observable asynchronously without guessed byte counts. */
  t = hex_port_i2c_start(h, tx, 0, 1, NULL, 0, 0, 0);
  CHECK(t > 0);
#if defined(NILFRAMEWORK_ESP32)
  fail_next = ESP_ERR_INVALID_RESPONSE;
  model_step();
#else
  i2c.error = HAL_I2C_ERROR_AF;
  model_step();
#endif
  CHECK(hex_port_async_poll(t, &r) == 0 && r.state == 2 && r.result == 4 &&
        r.transferred == 0);
  CHECK(hex_port_async_release(t) == 0);
  i2c.error = 0;
  t = hex_port_i2c_start(h, tx, 0, 1, rx, 0, 3, 2);
  CHECK(t > 0);
  model_hold_abort = 1;
  CHECK(hex_port_async_cancel(t) == 0);
  CHECK(hex_port_async_release(t) == HX_BUSY);
  model_hold_abort = 0;
  model_step();
  CHECK(hex_port_async_poll(t, &r) == 0 && r.state == 3);
  CHECK(hex_port_async_release(t) == 0);
  /* A bus timeout is an I2C transfer status (2), not a negative port error. */
  t = hex_port_i2c_start(h, tx, 0, 1, rx, 0, 3, 2);
  CHECK(t > 0);
  model_advance_ms(11);
  CHECK(hex_port_async_poll(t, &r) == 0);
  model_step();
  CHECK(hex_port_async_poll(t, &r) == 0 && r.state == 2 && r.result == 2 &&
        r.transferred == 0);
  CHECK(hex_port_async_release(t) == 0);
#if defined(NILFRAMEWORK_STM32)
  /* A bus that cannot be restored after quiescent DMA is terminal: buffers
     are released and the bus stays quarantined until it is closed/reopened. */
  t = hex_port_i2c_start(h, tx, 0, 1, rx, 0, 3, 2);
  CHECK(t > 0);
  CHECK(hex_port_async_cancel(t) == 0);
  fail_next = HAL_ERROR;
  CHECK(hex_port_async_poll(t, &r) == 0 && r.state == 3);
  CHECK(hex_port_async_release(t) == 0);
  CHECK(hex_port_i2c_start(h, tx, 0, 1, rx, 0, 3, 2) == HX_IO);
  CHECK(hex_i2c_close(h) == 0);
  h = hex_i2c_open(0, 72, 1);
  CHECK(h > 0);
  t = hex_port_i2c_start(h, tx, 0, 1, NULL, 0, 0, 0);
  CHECK(t > 0);
  model_step();
  CHECK(hex_port_async_poll(t, &r) == 0 && r.state == 1 && r.result == 1);
  CHECK(hex_port_async_release(t) == 0);
#endif
  t = hex_port_i2c_start(h, NULL, 0, 0, NULL, 0, 0, 2);
  CHECK(t > 0);
  CHECK(hex_port_async_poll(t, &r) == 0 && r.state == 1 && r.transferred == 0);
  CHECK(hex_i2c_close(h) == 0);
  CHECK(hex_port_deinit() == HX_BUSY);
  CHECK(hex_port_async_release(t) == 0);
  CHECK(hex_port_deinit() == 0);
  return 0;
}
