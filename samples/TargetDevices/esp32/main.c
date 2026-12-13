#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include "nilframework_port.h"
extern volatile int hex_demo_enable, hex_demo_result;
extern int hex_target_run(void);
void hex_demo_service(void) { vTaskDelay(1); }
void app_main(void) {
  /* Illustrative ESP32-C3 routes, not a validated physical board. */
#if CONFIG_IDF_TARGET_ESP32C6
  HxPortConfig c = {.pin_count=31,.allowed={0x003000fc},.timeout_ms=1000};
#else
  HxPortConfig c = {
      .pin_count = 22, .allowed = {0x000007fc}, .timeout_ms = 1000};
#endif
  c.spi[0] = (HxSpiBus){.sck = 4, .mosi = 5, .miso = 6};
  c.spi[1] = (HxSpiBus){.sck = -1, .mosi = -1, .miso = -1};
#if CONFIG_IDF_TARGET_ESP32C6
  c.i2c[0] = (HxI2cBus){.sda=20,.scl=21,.speed=1};
#else
  c.i2c[0] = (HxI2cBus){.sda = 8, .scl = 9, .speed = 1};
#endif
  c.i2c[1] = (HxI2cBus){.sda = -1, .scl = -1};
  while (!hex_demo_enable)
    vTaskDelay(10);
  hex_demo_result = hex_port_init(&c);
  if (!hex_demo_result)
    hex_demo_result = hex_target_run();
  for (;;)
    vTaskDelay(1000);
}
