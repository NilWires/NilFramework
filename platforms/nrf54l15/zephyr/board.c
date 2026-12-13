#include "nilframework_analog.h"
#include "nilframework_nrf54.h"
#include "nilframework_uart.h"
#include <zephyr/devicetree.h>
#include <zephyr/drivers/pinctrl.h>
PINCTRL_DT_DEFINE(DT_NODELABEL(spi22));
PINCTRL_DT_DEFINE(DT_NODELABEL(i2c21));
PINCTRL_DT_DEFINE(DT_NODELABEL(uart30));
PINCTRL_DT_DEFINE(DT_NODELABEL(pwm20));
#define DEVICE(label) DEVICE_DT_GET(DT_NODELABEL(label))
static HnSpi spi = {
    .ip = {DEVICE(spi22), 22, PINCTRL_DT_DEV_CONFIG_GET(DT_NODELABEL(spi22))},
    .sck = 32,
    .mosi = 33,
    .miso = 34,
    .max_hz = 8000000};
static HnI2c i2c = {
    .ip = {DEVICE(i2c21), 21, PINCTRL_DT_DEV_CONFIG_GET(DT_NODELABEL(i2c21))},
    .sda = 43,
    .scl = 47};
static HnUart uart = {
    .ip = {DEVICE(uart30), 30, PINCTRL_DT_DEV_CONFIG_GET(DT_NODELABEL(uart30))},
    .tx = 0,
    .rx = 1};
static HnDevice adc = {.device = DEVICE(adc), .hardware_id = 40};
static HnPwm pwm = {
    .ip = {DEVICE(pwm20), 41, PINCTRL_DT_DEV_CONFIG_GET(DT_NODELABEL(pwm20))},
    .pin = 42,
    .channel = 0};
/* Deliberately allow only fixture pins, not every bonded chip pin. UART20
 * console and external-flash pins cannot be opened through managed GPIO. */
static const HxPortConfig port = {
    .pin_count = 75,
    .allowed = {3, 0x0000bc0f, 0x00000200},
    .ports = {(void *)DEVICE(gpio0), (void *)DEVICE(gpio1),
              (void *)DEVICE(gpio2)},
    .timeout_ms = 250,
    .spi = {{32, 33, 34, &spi, 128000000}, {-1, -1, -1, NULL, 0}},
    .i2c = {{43, 47, &i2c, 0}, {-1, -1, NULL, 0}}};
static const HexAdcRoute input = {44, 0, 5, &adc};
static const HexPwmRoute output = {.pin = 42,
                                   .chip = 0,
                                   .channel = 0,
                                   .hardware_channel = 0,
                                   .instance = &pwm,
                                   .clock_hz = 16000000};
static const HexUartRoute serial = {
    .unit = 30, .tx = 0, .rx = 1, .rts = -1, .cts = -1, .instance = &uart};
int nilframework_nrf_board_init(void) {
  int e = hex_port_init(&port);
  if (e)
    return e;
  const HexAnalogConfig analog = {1, &input, 1, &output, 1, 100};
  e = hex_analog_init(&analog);
  if (e)
    return e;
  const HexUartConfig uart_config = {1, &serial, 1};
  return hex_uart_init(&uart_config);
}
