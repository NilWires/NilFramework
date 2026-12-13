#include "nilframework_uart.h"
#include "uart_sdk.h"
#if defined(NILFRAMEWORK_RP2354)
#include "../pico_devices/adapter_tests.c"
/* The fixed RP test routes are UART0 0/1 and UART1 4/5. Observe the actual
   GPIO spy state when the SDK enables RX, rather than accepting late muxing. */
int model_uart_mux_ready(int unit) {
  int tx=unit==1?4:0,rx=tx+1;
  return pins[tx].function==GPIO_FUNC_UART && pins[rx].function==GPIO_FUNC_UART;
}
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
  HexUartRoute r = {.unit = 0, .tx = 0, .rx = 1, .rts = -1, .cts = -1};
#if defined(NILFRAMEWORK_STM32)
  r.instance = &model_handle;
  r.alternate = 7;
  r.clock_hz = 42000000;
#endif
  HexUartConfig c = {1, &r, 1};
  return hex_uart_init(&c);
}
int model_board_finish(void) {
  int e = hex_uart_deinit();
  return e < 0 ? e : model_base_deinit();
}
void model_tick(unsigned n) {
#if defined(NILFRAMEWORK_RP2354)
  now += (uint64_t)n * 1000;
#else
  model_advance_ms(n);
#endif
}
int model_platform(void) {
#if defined(NILFRAMEWORK_RP2354)
  return 0;
#elif defined(NILFRAMEWORK_ESP32)
  return 1;
#else
  return 2;
#endif
}

int model_pair_init(void) {
  int e = base_init();
  if (e < 0)
    return e;
  HexUartRoute r[2] = {{.unit = 0, .tx = 0, .rx = 1, .rts = -1, .cts = -1},
                       {.unit = 1, .tx = 4, .rx = 5, .rts = -1, .cts = -1}};
#if defined(NILFRAMEWORK_STM32)
  static USART_TypeDef second_regs;
  static UART_HandleTypeDef second = {.Instance = &second_regs};
  r[0].instance = &model_handle;
  r[1].instance = &second;
  for (int i = 0; i < 2; i++) {
    r[i].alternate = 7;
    r[i].clock_hz = 42000000;
  }
#endif
  HexUartConfig c = {1, r, 2};
  return hex_uart_init(&c);
}
