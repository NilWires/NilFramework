#include "nilframework_port.h"
#include "sdk_model.h"
#define CHECK(x)                                                               \
  do {                                                                         \
    if (!(x))                                                                  \
      return __LINE__;                                                         \
  } while (0)
int run_port_contracts(void) {
  int64_t wait_start=hex_clock_ticks();
  CHECK(hex_thread_sleep_ms(3)==0 && hex_clock_ticks()-wait_start>=30000);
  CHECK(hex_thread_sleep_ms(0)==0 && hex_thread_sleep_ms(-1)<0);
#if defined(NILFRAMEWORK_STM32)
  /* SDK double advances instantly; this fixture never runs on a board. */
  wait_start=hex_clock_ticks();
  for(int i=0;i<3;i++)CHECK(hex_thread_sleep_ms(INT32_MAX)==0);
  CHECK(hex_clock_ticks()-wait_start>=INT64_C(3)*INT32_MAX*10000);
  uint32_t saved=__get_PRIMASK();__disable_irq();
  CHECK(hex_thread_sleep_ms(1)<0);__set_PRIMASK(saved);
#endif
  HxPortConfig c = {.pin_count = 32, .allowed = {UINT32_MAX}, .timeout_ms = 10};
  SPI_HandleTypeDef spi = {0};
  I2C_HandleTypeDef i2c = {0};
  GPIO_TypeDef gpio = {0};
  c.ports[0] = c.ports[1] = &gpio;
  c.spi[0] = (HxSpiBus){.sck = 4,
                        .mosi = 5,
                        .miso = 6,
                        .instance = &spi,
                        .peripheral_hz = 16000000};
  c.spi[1] = (HxSpiBus){.sck = -1, .mosi = -1, .miso = -1};
  c.i2c[0] = (HxI2cBus){.sda = 8, .scl = 9, .instance = &i2c, .speed = 1};
  c.i2c[1] = (HxI2cBus){.sda = -1, .scl = -1};
  int before = calls;
  CHECK(hex_port_init(&c) == 0 && calls == before);
  CHECK(hex_gpio_count() == 32);
  CHECK(hex_gpio_open(2, 3) == 0);
  CHECK(hex_gpio_write(2, 1) == 0);
  CHECK(hex_gpio_read(2) == 1);
  CHECK(hex_gpio_open(2, 3) == HX_BUSY);
  CHECK(hex_port_deinit() == HX_BUSY);
  CHECK(hex_gpio_close(2) == 0);
  CHECK(hex_gpio_close(2) == HX_HANDLE);
  CHECK(hex_gpio_open(4, 0) == 0);
  CHECK(hex_spi_open(0, 7, 1000000, 0, 0, 8, 0, 0) == HX_BUSY);
  CHECK(hex_gpio_close(4) == 0);
  int s = hex_spi_open(0, 7, 1000000, 0, 0, 8, 0, 0);
  CHECK(hex_spi_open(0, 7, 1000000, 0, 0, 8, 0, 0) == HX_SPI_DUPLICATE);
  CHECK(s > 0);
  CHECK(hex_gpio_open(4, 0) == HX_BUSY);
  CHECK(hex_gpio_open(7, 0) == HX_BUSY);
  int s2 = hex_spi_open(0, 10, 1000000, 0, 0, 8, 0, 0);
  CHECK(s2 > 0);
  CHECK(hex_spi_open(0, -1, 1000000, 0, 0, 8, 0, 0) == HX_BUSY);
  uint8_t w[6] = {0, 3, 4, 5, 0, 0}, r[6] = {9, 9, 9, 9, 9, 9};
  CHECK(hex_spi_transfer(s, w, 1, 3, r, 1, 3, 2, 8) == 0);
  CHECK(r[0] == 9 && r[1] == 3 && r[3] == 5 && r[4] == 9);
  uint8_t guard[3] = {0xaa, 0xbb, 0xcc}, read_only[3] = {1, 1, 1};
  CHECK(hex_spi_transfer(s, w, 1, 3, guard, 0, 0, 0, 8) == 0 &&
        guard[0] == 0xaa && guard[2] == 0xcc);
  CHECK(hex_spi_transfer(s, guard, 0, 0, read_only, 0, 3, 1, 8) == 0 &&
        read_only[0] == 0 && read_only[2] == 0);
  before = calls;
  CHECK(hex_spi_transfer(s, w, -1, 3, r, 0, 3, 2, 8) == HX_ARGUMENT &&
        calls == before);
  CHECK(hex_spi_transfer(s, w, 0, 3, r, 0, 2, 2, 8) == HX_ARGUMENT);
  CHECK(hex_spi_close(s) == 0);
  CHECK(hex_spi_transfer(s, w, 0, 1, r, 0, 1, 2, 8) == HX_HANDLE);
  CHECK(hex_gpio_open(4, 0) == HX_BUSY);
  CHECK(hex_spi_close(s2) == 0);
  CHECK(hex_gpio_open(4, 0) == 0);
  CHECK(hex_gpio_close(4) == 0);
  s = hex_spi_open(0, 7, 1000000, 3, 1, 16, 1, 0);
  CHECK(s > 0);
  uint16_t words[2] = {0x1234, 0xabcd}, got[2] = {0};
  CHECK(hex_spi_transfer(s, words, 0, 2, got, 0, 2, 2, 16) == 0);
  CHECK(got[0] == words[0] && got[1] == words[1]);
  CHECK(hex_spi_close(s) == 0);
  int h = hex_i2c_open(0, 0x48, 1);
  CHECK(h > 0);
  CHECK(hex_i2c_open(0, 0x48, 1) == HX_BUSY);
  int h2 = hex_i2c_open(0, 0x49, 1);
  CHECK(h2 > 0);
  CHECK(hex_gpio_open(8, 0) == HX_BUSY);
  int count = -1;
  before = repeated;
  CHECK(hex_i2c_transfer(h, w, 1, 1, r, 1, 3, 2, &count) == 1 && count == 4 &&
        repeated == before + 1);
  CHECK(r[1] == 0x40 && r[3] == 0x42 && r[0] == 9);
#if defined(NILFRAMEWORK_ESP32)
  CHECK(wire_address == 0x48);
  fail_next = ESP_ERR_TIMEOUT;
#else
  CHECK(wire_address == 0x90);
  fail_next = HAL_TIMEOUT;
#endif
  CHECK(hex_i2c_transfer(h, w, 0, 1, NULL, 0, 0, 0, &count) == 2 && count == 0);
#if defined(NILFRAMEWORK_ESP32)
  fail_next = ESP_ERR_INVALID_RESPONSE;
#else
  fail_next = HAL_ERROR;
#endif
  CHECK(hex_i2c_transfer(h, w, 0, 1, NULL, 0, 0, 0, &count) == 4 && count == 0);
  before = calls;
  CHECK(hex_i2c_transfer(h, w, -1, 1, r, 0, 1, 2, &count) == HX_ARGUMENT &&
        count == 0 && calls == before);
#if defined(NILFRAMEWORK_STM32)
  hold_sequence = 1;
  CHECK(hex_i2c_transfer(h, w, 0, 1, r, 0, 2, 2, &count) == 2 && count == 0);
  hold_sequence = 0;
  CHECK(hex_i2c_transfer(h, w, 0, 1, r, 0, 2, 2, &count) == 1 && count == 3);
#endif
  CHECK(hex_i2c_close(h) == 0);
  CHECK(hex_gpio_open(8, 0) == HX_BUSY);
  CHECK(hex_i2c_close(h2) == 0);
  CHECK(hex_gpio_open(8, 0) == 0);
  CHECK(hex_gpio_close(8) == 0);
  CHECK(hex_port_deinit() == 0);
  CHECK(hex_port_init(&c) == 0);
#if defined(NILFRAMEWORK_ESP32)
  /* Add-device failure and failed rollback reserve the bus until recovery. */
  fail_call1 = calls + 2;
  fail_value1 = ESP_ERR_TIMEOUT;
  fail_call2 = calls + 3;
  fail_value2 = ESP_ERR_TIMEOUT;
  CHECK(hex_spi_open(0, 7, 1000000, 0, 0, 8, 0, 0) == HX_CLEANUP);
  CHECK(hex_gpio_open(4, 0) == HX_BUSY);
  CHECK(hex_port_deinit() == 0);
  CHECK(hex_port_init(&c) == 0);
  s = hex_spi_open(0, 7, 1000000, 0, 0, 16, 0, 0);
  CHECK(s > 0);
  CHECK(hex_spi_transfer(s, words, 0, 2, got, 0, 2, 2, 16) == 0 &&
        first_wire_byte == 0x12);
  fail_call1 = calls + 2;
  fail_value1 = ESP_ERR_TIMEOUT;
  CHECK(hex_spi_close(s) == HX_TIMEOUT);
  before = calls;
  CHECK(hex_spi_transfer(s, words, 0, 2, got, 0, 2, 2, 16) == HX_HANDLE &&
        calls == before);
  CHECK(hex_spi_close(s) == 0);
  CHECK(hex_gpio_open(4, 0) == 0);
  CHECK(hex_gpio_close(4) == 0);
  h = hex_i2c_open(0, 0x48, 1);
  CHECK(h > 0);
  fail_call1 = calls + 2;
  fail_value1 = ESP_ERR_TIMEOUT;
  CHECK(hex_i2c_close(h) == HX_TIMEOUT);
  CHECK(hex_i2c_transfer(h, w, 0, 1, r, 0, 1, 2, &count) == HX_HANDLE &&
        count == 0);
  CHECK(hex_i2c_close(h) == 0);
#else
  fail_next = HAL_ERROR;
  CHECK(hex_spi_open(0, 7, 1000000, 0, 0, 8, 0, 0) < 0);
  CHECK(hex_gpio_open(4, 0) == 0);
  CHECK(hex_gpio_close(4) == 0);
  fail_call1 = calls + 1;
  fail_value1 = HAL_ERROR;
  fail_call2 = calls + 2;
  fail_value2 = HAL_ERROR;
  CHECK(hex_spi_open(0, 7, 1000000, 0, 0, 8, 0, 0) == HX_CLEANUP);
  CHECK(hex_gpio_open(4, 0) == HX_BUSY);
  CHECK(hex_port_deinit() == 0);
  CHECK(hex_port_init(&c) == 0);
  fail_call1 = calls + 1;
  fail_call2 = calls + 2;
  CHECK(hex_i2c_open(0, 0x48, 1) == HX_CLEANUP);
  CHECK(hex_gpio_open(8, 0) == HX_BUSY);
  CHECK(hex_port_deinit() == 0);
  CHECK(hex_port_init(&c) == 0);
#endif
  CHECK(hex_port_deinit() == 0);
  before = calls;
  c.spi[0].mosi = 4;
  CHECK(hex_port_init(&c) == HX_ARGUMENT && calls == before);
  return 0;
}
