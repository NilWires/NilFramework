#include "nilframework_analog.h"
#include "nilframework_nrf54.h"
#include "nilframework_uart.h"
#include "sdk.h"
#include <errno.h>
extern int nilframework_nrf_board_init(void);
#define CHECK(x)                                                               \
  do {                                                                         \
    if (!(x))                                                                  \
      return __LINE__;                                                         \
  } while (0)
int run_contracts(void) {
  CHECK(!nilframework_nrf_board_init());
  CHECK(hex_gpio_open(36, 0) == HX_ARGUMENT); /* console reserved */
  CHECK(hex_gpio_open(48, 0) == HX_ARGUMENT); /* P1.16 unbonded */
  CHECK(hex_gpio_open(73, 3) == 0);
  CHECK(!hex_gpio_write(73, 1));
  CHECK(hex_gpio_read(73) == 1);
  CHECK(!hex_gpio_close(73));
  CHECK(!hex_gpio_open(45, 0));
  int generation = hex_gpio_irq_configure(45, 3);
  CHECK(generation > 0);
  CHECK(!gpio_pin_set_raw(&sdk_gpio[1], 13, 1));
  int pin, edge, token;
  CHECK(hex_gpio_irq_poll(&pin, &edge, &token) == 1 && pin == 45 && edge == 1 &&
        token == generation);
  CHECK(!hex_gpio_close(45));
  CHECK(hex_gpio_irq_poll(&pin, &edge, &token) == 0);
  HnDevice a = {.device = &sdk_spi, .hardware_id = 22},
           b = {.device = &sdk_uart, .hardware_id = 22};
  CHECK(!hn_claim(&a));
  CHECK(hn_claim(&b) == HX_BUSY);
  hn_release(&a);
  CHECK(!hn_claim(&b));
  hn_release(&b);
  int spi = hex_spi_open(0, 35, 1000000, 0, 0, 8, 0, 0);
  CHECK(spi > 0);
  CHECK(hex_gpio_open(32, 0) == HX_BUSY);
  CHECK(hex_spi_open(0, 35, 1000000, 0, 0, 8, 0, 0) == HX_SPI_DUPLICATE);
  uint8_t tx[4] = {1, 2, 3, 4}, rx[4] = {0};
  int task = hex_port_spi_start(spi, tx, 0, 4, rx, 0, 4, 2, 8);
  CHECK(task > 0);
  HxAsyncResult result;
  CHECK(!hex_port_async_poll(task, &result) && !result.state);
  sdk_work_hold = 1;
  sdk_pump();
  CHECK(!hex_port_async_poll(task, &result) && !result.state);
  CHECK(hex_spi_close(spi) == HX_BUSY);
  sdk_work_hold = 0;
  sdk_pump();
  CHECK(!hex_port_async_poll(task, &result) && result.state == 1 &&
        result.transferred == 4);
  CHECK(rx[3] == 4);
  CHECK(!hex_port_async_release(task));
  task = hex_port_spi_start(spi, tx, 0, 4, rx, 0, 4, 2, 8);
  CHECK(task > 0);
  CHECK(!hex_port_async_cancel(task));
  CHECK(hex_port_async_release(task) == HX_BUSY);
  sdk_pump();
  CHECK(!hex_port_async_poll(task, &result) && result.state == 3);
  CHECK(!hex_port_async_release(task));
  task = hex_port_spi_start(spi, tx, 0, 4, rx, 0, 4, 2, 8);
  CHECK(task > 0);
  k_busy_wait(300000);
  CHECK(!hex_port_async_poll(task, &result) && !result.state);
  sdk_pump();
  CHECK(!hex_port_async_poll(task, &result) && result.state == 2 &&
        result.result == HX_TIMEOUT);
  CHECK(!hex_port_async_release(task));
  sdk_fail = -EIO;
  CHECK(hex_spi_transfer(spi, tx, 0, 4, rx, 0, 4, 2, 8) < 0);
  int i2c = hex_i2c_open(0, 0x48, 0);
  CHECK(i2c > 0);
  uint8_t reading[4]={0};
  int st=hex_port_spi_start(spi,tx,0,4,rx,0,4,2,8);
  int it=hex_port_i2c_start(i2c,tx,0,1,reading,0,4,2);
  CHECK(st>0 && it>0);tx[0]=99;
  CHECK(hex_spi_close(spi)==HX_BUSY && hex_i2c_close(i2c)==HX_BUSY);
  sdk_pump();
  CHECK(!hex_port_async_poll(st,&result) && result.state==1 && rx[0]==1);
  CHECK(!hex_port_async_poll(it,&result) && result.state==1 && result.transferred==5 && reading[3]==0x43);
  CHECK(!hex_port_async_release(st) && !hex_port_async_release(it));tx[0]=1;
  sdk_fail=-EIO;CHECK(hex_spi_close(spi)==HX_CLEANUP);CHECK(hex_gpio_open(35,0)==HX_BUSY);
  CHECK(!hex_spi_close(spi));
  int count = 0;
  CHECK(hex_i2c_transfer(i2c, tx, 0, 1, rx, 0, 4, 2, &count) == 1 &&
        count == 5 && rx[0] == 0x40);
  CHECK(sdk_stop_count > 0);
  CHECK(!hex_i2c_close(i2c));
  int adc = hex_adc_open(0);
  CHECK(adc > 0);
  CHECK(hex_adc_read(adc) == 2048);
  sdk_adc_hold = 1;
  CHECK(hex_adc_read(adc) == HX_CLEANUP);
  CHECK(hex_adc_close(adc) == HX_CLEANUP);
  CHECK(hex_gpio_open(44, 0) == HX_BUSY);
  sdk_complete_adc();
  sdk_adc_hold = 0;
  CHECK(!hex_adc_close(adc));
  int actual;
  int pwm = hex_pwm_open(0, 0, 42, 1000, 5000, &actual);
  CHECK(pwm > 0 && actual == 1000);
  CHECK(!hex_pwm_run(pwm, 1));
  sdk_fail = -EIO;
  CHECK(hex_pwm_close(pwm) < 0);
  CHECK(hex_gpio_open(42, 0) == HX_BUSY);
  CHECK(!hex_pwm_close(pwm));
  int uart = hex_uart_open(0, 115200, 0, 8, 1, 0, 0, 256);
  CHECK(uart > 0);
  CHECK(hex_uart_write(uart, tx, 0, 4) == 4);
  CHECK(hex_uart_read(uart, rx, 0, 4) == 4 && rx[2] == 3);
  sdk_uart_hold = 1;
  CHECK(hex_uart_close(uart) == HX_CLEANUP);
  CHECK(hex_gpio_open(0, 0) == HX_BUSY);
  sdk_uart_hold = 0;
  CHECK(!hex_uart_close(uart));
  CHECK(!hex_analog_deinit());
  CHECK(!hex_uart_deinit());
  CHECK(!hex_port_deinit());
  return 0;
}
