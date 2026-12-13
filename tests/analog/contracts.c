#include "analog_internal.h"
#include "analog_sdk.h"
#include "nilframework_devices.h"
#include "nilframework_pulse.h"
extern int model_board_init(void), model_board_finish(void),
    model_base_deinit(void), model_pin(int);
extern int model_output_enabled(int pin), model_output_level(int pin);
#define CHECK(x)                                                               \
  do {                                                                         \
    if (!(x))                                                                  \
      return __LINE__;                                                         \
  } while (0)
int run_analog_contracts(void) {
  CHECK(model_board_init() == 0);
  CHECK(hex_adc_info(0) == 2 && hex_adc_info(1) == 12 && hex_adc_info(9) < 0);
  int a = hex_adc_open(0);
  int actual = 0;
  CHECK(a > 0);
  CHECK(hex_pwm_open(-1, -1, model_pin(0), 1000, 5000, &actual) == AX_BUSY);
  CHECK(hex_adc_open(0) == AX_BUSY);
  CHECK(hex_gpio_open(model_pin(0), 0) < 0);
#if defined(NILFRAMEWORK_RP2354) || defined(NILFRAMEWORK_BOARD_BUS_MAP)
  int bus = 1;
#else
  int bus = 0;
#endif
  CHECK(hex_spi_info(bus,0)>0 && hex_spi_info(bus,1)>=hex_spi_info(bus,0));
  CHECK(hex_spi_info(bus,2)<0 && hex_spi_info(100,0)<0);
#if defined(NILFRAMEWORK_ESP32)
  fail_next=ESP_ERR_TIMEOUT;
  CHECK(hex_spi_info(bus,0)==AX_IO);
#endif
  CHECK(hex_spi_open(bus, -1, 1000000, 0, 0, 8, 0, 0) == AX_BUSY);
  CHECK(model_base_deinit() < 0);
  model_sample(2048);
  CHECK(hex_adc_read(a) == 2048);
  CHECK(model_selected_channel() == 0);
  int second = hex_adc_open(1);
  CHECK(second > 0);
  CHECK(hex_adc_read(second) == 2048 && model_selected_channel() == 1);
  CHECK(hex_adc_close(second) == 0);
  CHECK(hex_adc_close(a) == 0);
  CHECK(hex_adc_read(a) == AX_HANDLE);
  int b = hex_adc_open(0);
  CHECK(b > a);
  CHECK(hex_adc_close(a) == AX_HANDLE);
  CHECK(hex_adc_close(b) == 0);
  int spi = hex_spi_open(bus, -1, 1000000, 0, 0, 8, 0, 0);
  CHECK(spi > 0);
  CHECK(hex_adc_open(0) == AX_BUSY);
  CHECK(hex_spi_close(spi) == 0);
  CHECK(hex_gpio_open(3,2)==0);
  CHECK(hex_devices_borrow_gpio_input(3)==0);
  CHECK(hex_devices_borrow_gpio_input(3)<0 && hex_gpio_read(3)>=0);
  CHECK(hex_gpio_close(3)<0 && hex_gpio_mode(3,3)<0 && hex_gpio_write(3,1)<0 && hex_gpio_irq_configure(3,1)<0);
  CHECK(model_base_deinit()<0);
  CHECK(hex_devices_release_gpio_input(3)==0 && hex_devices_release_gpio_input(3)<0);
  CHECK(hex_gpio_mode(3,3)==0 && hex_gpio_write(3,1)==0);
  CHECK(hex_devices_borrow_gpio_input(3)<0 && hex_gpio_close(3)==0);
  int p = hex_pwm_open(-1, -1, 2, 1000, 5000, &actual);
  CHECK(p > 0 && actual >= 999 && actual <= 1001);
  CHECK(hex_gpio_open(2, 3) < 0);
  CHECK(hex_pwm_open(-1, -1, 2, 1000, 5000, &actual) == AX_BUSY);
#if defined(NILFRAMEWORK_RP2354)
  CHECK(hex_pwm_open(-1, -1, 18, 1000, 5000, &actual) == AX_BUSY);
#endif
  int q = hex_pwm_open(-1, -1, 3, 1000, 5000, &actual);
  CHECK(q > 0);
  CHECK(hex_pwm_run(p, 1) == 0 && hex_pwm_run(q, 1) == 0);
  CHECK(model_output_enabled(2) && model_output_enabled(3));
  int first_level = model_output_level(2), half = model_output_level(3);
  CHECK(first_level > 0 && half > 0);
  CHECK(hex_pwm_duty(q, 0) == 0 && model_output_level(3) == 0 &&
        model_output_level(2) == first_level);
  CHECK(hex_pwm_frequency(p, 500) == AX_BUSY);
  CHECK(hex_pwm_frequency(p, 1000) > 0);
  CHECK(hex_pwm_run(p, 0) == 0 && hex_pwm_duty(q, 10000) == 0);
  CHECK(!model_output_enabled(2) && model_output_enabled(3) &&
        model_output_level(3) > half);
  CHECK(hex_pwm_close(p) == 0);
  CHECK(hex_pwm_frequency(q, 500) > 0);
  CHECK(hex_pwm_close(q) == 0);
  CHECK(hex_pwm_duty(q, 1) == AX_HANDLE);
  CHECK(hex_pwm_open(-1, -1, 2, 0, 5000, &actual) < 0);
  CHECK(hex_pwm_open(-1, -1, 2, 1000, 10001, &actual) < 0);
  CHECK(hex_pwm_open(-1, -1, 2, 1000, 1000, NULL) < 0);
#if defined(NILFRAMEWORK_ESP32)
  model_fault(2);
  model_fault(4);
  CHECK(hex_adc_open(0) == AX_CLEANUP);
  CHECK(model_units() == 1);
  CHECK(hex_gpio_open(model_pin(0), 0) < 0);
  CHECK(hex_analog_recover() == 0 && model_units() == 0);
  model_fault(1);
  CHECK(hex_adc_open(0) < 0);
  CHECK(model_units() == 0);
  CHECK(hex_gpio_open(model_pin(0), 0) == 0);
  CHECK(hex_gpio_close(model_pin(0)) == 0);
#endif
  a = hex_adc_open(0);
  CHECK(a > 0);
  model_fault(3);
  CHECK(hex_adc_read(a) < 0);
#if defined(NILFRAMEWORK_RP2354)
  CHECK(hex_adc_read(a) == AX_BUSY);
  CHECK(hex_adc_close(a) == AX_CLEANUP);
  model_sample(1024);
#else
  model_sample(1024);
  CHECK(hex_adc_read(a) == 1024);
#endif
  CHECK(hex_adc_close(a) == 0);
#if defined(NILFRAMEWORK_STM32)
  a = hex_adc_open(0);
  CHECK(a > 0);
  model_fault(4);
  CHECK(hex_adc_read(a) == AX_CLEANUP);
  CHECK(hex_adc_read(a) == AX_BUSY);
  CHECK(hex_adc_close(a) == 0);
#endif
#if !defined(NILFRAMEWORK_RP2354)
  model_fault(6);
  CHECK(hex_pwm_open(-1, -1, 2, 1000, 5000, &actual) < 0);
  CHECK(hex_gpio_open(2, 0) == 0);
  CHECK(hex_gpio_close(2) == 0);
  p = hex_pwm_open(-1, -1, 2, 1000, 5000, &actual);
  CHECK(p > 0);
  model_fault(8);
  CHECK(hex_pwm_run(p, 1) < 0);
  CHECK(hex_pwm_run(p, 1) == AX_CLEANUP);
  CHECK(hex_pwm_close(p) == 0);
#endif
  for (int i = 0; i < 32; i++) {
    a = hex_adc_open(0);
    CHECK(a > 0);
    CHECK(hex_adc_close(a) == 0);
    p = hex_pwm_open(-1, -1, 2, 1000, 5000, &actual);
    CHECK(p > 0);
    CHECK(hex_pwm_run(p, 1) == 0);
    CHECK(hex_pwm_close(p) == 0);
  }
  CHECK(model_board_finish() == 0 && model_units() == 0);
  CHECK(hex_adc_info(0) < 0);
  return 0;
}
