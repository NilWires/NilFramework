#include "uart_internal.h"
#include "uart_sdk.h"
extern int model_board_init(void), model_board_finish(void),
    model_base_deinit(void), model_pair_init(void);
#define CHECK(x)                                                               \
  do {                                                                         \
    if (!(x))                                                                  \
      return __LINE__;                                                         \
  } while (0)
static int open_port(void) {
  return hex_uart_open(0, 115200, 0, 8, 1, 0, 0, 4);
}
extern int32_t hex_gpio_open(int32_t, int32_t), hex_gpio_close(int32_t);
int run_uart_contracts(void) {
  CHECK(model_board_init() == 0);
  CHECK(hex_uart_count() == 1);
#if defined(NILFRAMEWORK_ESP32)
  CHECK(hex_esp32_uart_function(196864,0,0)==0);
  CHECK(hex_esp32_uart_function(196866,0,0)==-1);
  CHECK(hex_esp32_uart_function(197120,0,0)==UX_UNSUPPORTED);
  CHECK(hex_esp32_uart_function(196868,0,0)==UX_UNSUPPORTED);
  CHECK(hex_esp32_uart_function(196864,6,2)==UX_ARGUMENT);
#endif
  CHECK(hex_uart_validate(0, 115200, 0, 8, 1, 1, 0, 4) == UX_UNSUPPORTED);
  int g = hex_gpio_open(0, 0);
  CHECK(g == 0);
  CHECK(open_port() == UX_BUSY);
  CHECK(hex_gpio_close(0) == 0);
  int t = open_port();
  CHECK(t > 0);
#if defined(NILFRAMEWORK_STM32)
  /* Report the line error once, then keep receiving without reopening. */
  uint8_t recovered=0;
  model_inject(0x51,HEX_UART_PARITY);
  CHECK(hex_uart_read(t,&recovered,0,1)==UX_IO);
  CHECK(hex_uart_read(t,&recovered,0,1)==0);
  model_inject(0x52,0);
  CHECK(hex_uart_read(t,&recovered,0,1)==1 && recovered==0x52);
  CHECK(hex_uart_configure(t,115200,0,8,1,0,0,4)==0);
#endif
  CHECK(open_port() == UX_BUSY);
  CHECK(model_base_deinit() < 0);
  CHECK(hex_uart_deinit() == UX_BUSY);
  hex_uart_rx(t, 10, 0);
  hex_uart_rx(t, 11, 0);
  CHECK(hex_uart_events(t, 3) == 0);
  hex_uart_rx(t, 12, 0);
  CHECK(hex_uart_events(t, 3) == 1);
  CHECK(hex_uart_events(t, 3) == 0);
  uint8_t b[8] = {0};
  CHECK(hex_uart_peek(t, b, 2, 8 - 2) == 3 && b[2] == 10 && b[4] == 12);
  CHECK(hex_uart_status(t, 0) == 3);
  CHECK(hex_uart_consume(t, 2) == 0);
  CHECK(hex_uart_read(t, b, 0, 8) == 1 && b[0] == 12);
  CHECK(hex_uart_control(t, 0, 33) == 0);
  hex_uart_rx(t, 33, 0);
  hex_uart_rx(t, 44, 0);
  CHECK(hex_uart_events(t, 9) == 2);
  CHECK(hex_uart_read(t, b, 0, 8) == 1 && b[0] == 33);
  CHECK(hex_uart_read(t, b, 0, 8) == 1 && b[0] == 44);
  for (int i = 0; i < 5; i++)
    hex_uart_rx(t, i, 0);
  CHECK(hex_uart_status(t, 2) == 1);
  CHECK(hex_uart_read(t, b, 0, 8) == UX_IO);
  CHECK(hex_uart_read(t, b, 0, 8) == 4);
  CHECK(hex_uart_read(t, b, -1, 1) == UX_ARGUMENT);
  CHECK(hex_uart_configure(t, 57600, 0, 8, 1, 0, 0, 5) == UX_ARGUMENT);
  CHECK(hex_uart_close(t) == 0);
  CHECK(hex_uart_close(t) == UX_HANDLE);
  int next = open_port();
  CHECK(next > t);
  hex_uart_rx(t, 99, 0);
  CHECK(hex_uart_status(next, 0) == 0);
  CHECK(hex_uart_close(next) == 0);
#if !defined(NILFRAMEWORK_RP2354)
  /* Failed acquisition plus failed cleanup must reserve the route until
   * recovery. */
  model_fault(3);
#if defined(NILFRAMEWORK_ESP32)
  fail_next = -1; /* GPIO reset during cleanup fails once. */
#else
  model_fault(4); /* HAL deinit after failed receive arm fails once. */
#endif
  CHECK(open_port() == UX_CLEANUP);
  CHECK(open_port() == UX_BUSY);
  CHECK(model_base_deinit() < 0);
  CHECK(hex_uart_recover() == 0);
  CHECK(model_units() == 0);
  next = open_port();
  CHECK(next > 0);
  CHECK(hex_uart_close(next) == 0);
#endif
  CHECK(model_board_finish() == 0);
  CHECK(model_units() == 0);
#if defined(NILFRAMEWORK_ESP32)
  CHECK(hex_esp32_uart_function(196864,0,0)==UX_UNSUPPORTED);
#endif
  CHECK(model_pair_init() == 0);
  CHECK(hex_uart_count() == 2);
  int a = open_port(), z = hex_uart_open(1, 115200, 0, 8, 1, 0, 0, 4);
  CHECK(a > 0 && z > a && model_units() == 2);
  hex_uart_rx(a, 71, 0);
  hex_uart_rx(z, 93, 0);
  CHECK(hex_uart_read(z, b, 0, 1) == 1 && b[0] == 93);
  CHECK(hex_uart_read(a, b, 0, 1) == 1 && b[0] == 71);
  CHECK(hex_uart_close(a) == 0 && hex_uart_status(z, 0) == 0);
  CHECK(hex_uart_close(z) == 0 && model_units() == 0);
  CHECK(model_board_finish() == 0);
  return 0;
}
