#include "analog_internal.h"
#include "analog_sdk.h"
#if defined(NILFRAMEWORK_RP2354)
#include "../pico_devices/adapter_tests.c"
static int base_init(void) {
  HexRpDevicesConfig c = setup();
  if (NUM_BANK0_GPIOS == 48)
    c.spi[1] = (HexRpSpiPins){42, 43, 40};
  else
    c.spi[1] = (HexRpSpiPins){26, 27, 24};
  return hex_rp2354_devices_init(&c);
}
int model_base_deinit(void) { return hex_rp2354_devices_deinit(); }
int model_pin(int index) {
  return index < 2 ? (NUM_BANK0_GPIOS == 48 ? 40 : 26) + index : index;
}
#else
#include "nilframework_port.h"
#if defined(NILFRAMEWORK_ESP32) && defined(NILFRAMEWORK_BOARD_BUS_MAP)
int hex_board_spi_slot(int bus){return bus>=1 && bus<=2?bus-1:-1;}
int hex_board_i2c_slot(int bus){return bus>=1 && bus<=2?bus-1:-1;}
#endif
static ADC_HandleTypeDef adc = {
    .Instance = &adc,
    .Init = {.Resolution = ADC_RESOLUTION_12B, .NbrOfConversion = 1}};
static TIM_HandleTypeDef timer = {.Instance = &timer};
static GPIO_TypeDef port;
static SPI_HandleTypeDef spi;
static int base_init(void) {
  HxPortConfig c = {.pin_count = 32, .allowed = {UINT32_MAX}, .timeout_ms = 10};
  c.ports[0] = c.ports[1] = &port;
  c.spi[0] = (HxSpiBus){.sck = 0,
                        .mosi = 1,
                        .miso = 5,
                        .instance = &spi,
                        .peripheral_hz = 16000000};
  c.spi[1] = (HxSpiBus){.sck = -1, .mosi = -1, .miso = -1};
  c.i2c[0] = c.i2c[1] = (HxI2cBus){.sda = -1, .scl = -1};
#if defined(SAMPLE_I2C_FAST_FIXTURE)
  c.i2c[0].speed=c.i2c[1].speed=1;
#endif
  return hex_port_init(&c);
}
int model_base_deinit(void) { return hex_port_deinit(); }
int model_pin(int index) { return index; }
int32_t hex_stm32_delay_us(int32_t us,
                           int32_t yield); /* supplied by existing SDK double */
#endif
int model_board_init(void) {
  int e = base_init();
  if (e < 0)
    return e;
  HexAdcRoute a[2] = {{.pin = model_pin(0), .unit = 0, .channel = 0},
                      {.pin = model_pin(1), .unit = 0, .channel = 1}};
  HexPwmRoute p[5] = {
      {.pin = 2, .chip = 0, .channel = 0, .hardware_channel = 0},
      {.pin = 3, .chip = 0, .channel = 1, .hardware_channel = 1},
      {.pin = 4, .chip = 1, .channel = 0, .hardware_channel = 2}};
  p[3] = (HexPwmRoute){
      .pin = model_pin(0), .chip = 2, .channel = 3, .hardware_channel = 3};
  int pwm_count = 4;
#if defined(NILFRAMEWORK_RP2354)
  p[0].chip = p[1].chip = 1;
  p[2].chip = 2;
  p[2].hardware_channel = 0;
  p[3].chip = (int)pwm_gpio_to_slice_num((unsigned)p[3].pin);
  p[3].hardware_channel = pwm_gpio_to_channel((unsigned)p[3].pin);
  p[4] =
      (HexPwmRoute){.pin = 18, .chip = 1, .channel = 2, .hardware_channel = 0};
  pwm_count = 5;
#elif defined(NILFRAMEWORK_STM32)
  for (int i = 0; i < 2; i++) {
    a[i].instance = &adc;
    p[i].instance = &timer;
    p[i].clock_hz = 84000000;
    p[i].alternate = 1;
    p[i].hardware_channel = (unsigned)i * 4;
  }
  p[2].instance = &timer;
  p[2].clock_hz = 84000000;
  p[2].hardware_channel = 8;
  p[2].alternate = 1;
  p[3].instance = &timer;
  p[3].clock_hz = 84000000;
  p[3].hardware_channel = 12;
  p[3].alternate = 1;
#endif
  HexAnalogConfig c = {.version = 1,
                       .adc = a,
                       .adc_count = 2,
                       .pwm = p,
                       .pwm_count = pwm_count,
                       .timeout_ms = 1};
  return hex_analog_init(&c);
}
int model_board_finish(void) {
  int e = hex_analog_deinit();
  if (e < 0)
    return e;
  return model_base_deinit();
}
int model_chip(void) {
#if defined(NILFRAMEWORK_RP2354)
  return 1;
#else
  return 0;
#endif
}
int model_output_enabled(int pin) {
#if defined(NILFRAMEWORK_RP2354)
  return pins[pin].function == GPIO_FUNC_PWM &&
         model_pwm_running((int)pwm_gpio_to_slice_num((unsigned)pin));
#else
  return model_pwm_running(pin - 2);
#endif
}
int model_platform(void){
#if defined(NILFRAMEWORK_RP2354)
return 0;
#elif defined(NILFRAMEWORK_ESP32)
return 1;
#else
return 2;
#endif
}
int model_output_level(int pin) {
#if defined(NILFRAMEWORK_RP2354)
  return model_pwm_level((int)(pwm_gpio_to_slice_num((unsigned)pin) * 2 +
                               pwm_gpio_to_channel((unsigned)pin)));
#else
  return model_pwm_level(pin - 2);
#endif
}
