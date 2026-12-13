#include "nilframework_port.h"
#include "nilframework_analog.h"
#include "nilframework_uart.h"
extern int hex_board_init(void),hex_board_deinit(void);
extern void model_edge(int),model_progress(void);
#if defined(NILFRAMEWORK_STM32)
extern int model_hold_dma,model_fail_abort,model_fail_stop;
extern int model_init_fault,model_dma_units,model_adc_units;
extern int model_i2c_sda_stuck,model_i2c_scl_stuck,model_i2c_clear_clocks,model_i2c_release_after;
extern int model_i2c_high_bits;
#endif
#define CHECK(x) do{if(!(x))return __LINE__;}while(0)
void hex_fixture_edge(int level){model_edge(level);}
void hex_fixture_advance(int ms){(void)hex_thread_sleep_ms(ms);}
int run_fixture_contracts(void){
#if defined(NILFRAMEWORK_STM32)
 model_init_fault=2;CHECK(hex_board_init()==HX_IO);CHECK(!model_dma_units && !model_adc_units);
#endif
 CHECK(!hex_board_init());CHECK(hex_gpio_open(13,0)<0 || FIXTURE_LED==13); /* reserved/absent fixture pin */
 CHECK(!hex_gpio_open(FIXTURE_INPUT,0));int g=hex_gpio_irq_configure(FIXTURE_INPUT,3);CHECK(g>0);
 model_edge(1);int32_t pin,edge,token;CHECK(hex_gpio_irq_poll(&pin,&edge,&token)==1 && pin==FIXTURE_INPUT && edge==1 && token==g);
 CHECK(!hex_gpio_close(FIXTURE_INPUT));CHECK(hex_gpio_irq_poll(&pin,&edge,&token)==0);
 int spi=hex_spi_open(FIXTURE_SPI_BUS,FIXTURE_CS,1000000,0,0,8,0,0);CHECK(spi>0);
 uint8_t tx[4]={1,7,128,255},rx[4]={0};int t=hex_port_spi_start(spi,tx,0,4,rx,0,4,2,8);CHECK(t>0);tx[0]=33;
 CHECK(hex_spi_close(spi)==HX_BUSY);HxAsyncResult result={0};
 for(int j=0;j<20 && !result.state;j++){model_progress();CHECK(!hex_port_async_poll(t,&result));}
 CHECK(result.state==1 && rx[0]==1 && rx[3]==255);CHECK(!hex_port_async_release(t));
#if defined(NILFRAMEWORK_STM32)
 model_hold_dma=model_fail_abort=1;t=hex_port_spi_start(spi,tx,0,4,rx,0,4,2,8);CHECK(t>0);CHECK(!hex_port_async_cancel(t));CHECK(hex_port_async_release(t)==HX_BUSY);CHECK(hex_spi_close(spi)==HX_BUSY);
 model_fail_abort=model_hold_dma=0;CHECK(!hex_port_async_cancel(t));CHECK(!hex_port_async_poll(t,&result) && result.state==3);CHECK(!hex_port_async_release(t));
 model_hold_dma=model_fail_abort=1;rx[0]=91;t=hex_port_spi_start(spi,tx,0,4,rx,0,4,2,8);CHECK(t>0);
 for(int j=0;j<30;j++){model_progress();CHECK(!hex_port_async_poll(t,&result));}CHECK(!result.state);CHECK(hex_spi_close(spi)==HX_BUSY);
 model_hold_dma=model_fail_abort=0;model_progress();CHECK(!hex_port_async_poll(t,&result) && result.state==2 && result.result==HX_TIMEOUT && rx[0]==91);CHECK(!hex_port_async_release(t));
#endif
 CHECK(!hex_spi_close(spi));
#if defined(NILFRAMEWORK_STM32_G0)||defined(NILFRAMEWORK_STM32_G4)
 model_i2c_sda_stuck=1;model_i2c_clear_clocks=0;model_i2c_release_after=9;
 model_i2c_high_bits=1u<<2; /* A high data bit must not terminate bus clearing. */
#endif
 int i2c=hex_i2c_open(FIXTURE_I2C_BUS,0x48,0);CHECK(i2c>0);int32_t count;CHECK(hex_i2c_transfer(i2c,tx,0,1,rx,0,4,2,&count)==1 && count==5 && rx[3]==0x43);
#if defined(NILFRAMEWORK_STM32_G0)||defined(NILFRAMEWORK_STM32_G4)
 CHECK(!model_i2c_sda_stuck && model_i2c_clear_clocks==9);
 model_hold_dma=1;t=hex_port_i2c_start(i2c,tx,0,1,rx,0,4,2);CHECK(t>0);
 model_i2c_sda_stuck=1;model_i2c_clear_clocks=0;CHECK(!hex_port_async_cancel(t));
 CHECK(!hex_port_async_poll(t,&result) && result.state==3);CHECK(!model_i2c_sda_stuck && model_i2c_clear_clocks==9);
 CHECK(!hex_port_async_release(t));model_hold_dma=0;
 /* A target that never releases SDA: the cancelled operation still ends, and
    the bus stays quarantined until it is closed and reopened. */
 model_hold_dma=1;t=hex_port_i2c_start(i2c,tx,0,1,rx,0,4,2);CHECK(t>0);
 model_i2c_sda_stuck=1;model_i2c_release_after=0;model_i2c_clear_clocks=0;CHECK(!hex_port_async_cancel(t));
 CHECK(!hex_port_async_poll(t,&result) && result.state==3);CHECK(!hex_port_async_release(t));model_hold_dma=0;
 CHECK(hex_port_i2c_start(i2c,tx,0,1,rx,0,4,2)==HX_IO);
 CHECK(!hex_i2c_close(i2c));model_i2c_sda_stuck=0;model_i2c_release_after=9;
 i2c=hex_i2c_open(FIXTURE_I2C_BUS,0x48,0);CHECK(i2c>0);
#endif
#if defined(NILFRAMEWORK_STM32)
 model_hold_dma=model_fail_abort=1;t=hex_port_i2c_start(i2c,tx,0,1,rx,0,4,2);CHECK(t>0);CHECK(!hex_port_async_cancel(t));CHECK(hex_port_async_release(t)==HX_BUSY);CHECK(hex_i2c_close(i2c)==HX_BUSY);
 model_hold_dma=model_fail_abort=0;CHECK(!hex_port_async_cancel(t));CHECK(!hex_port_async_poll(t,&result) && result.state==3);CHECK(!hex_port_async_release(t));
 CHECK(hex_i2c_transfer(i2c,tx,0,1,rx,0,4,2,&count)==1 && count==5);
#endif
 CHECK(!hex_i2c_close(i2c));
#if defined(NILFRAMEWORK_STM32_G0)||defined(NILFRAMEWORK_STM32_G4)
 model_i2c_high_bits=0;model_i2c_scl_stuck=1;CHECK(hex_i2c_open(FIXTURE_I2C_BUS,0x48,0)<0);model_i2c_scl_stuck=0;
 model_i2c_sda_stuck=1;model_i2c_release_after=0;model_i2c_clear_clocks=0;
 CHECK(hex_i2c_open(FIXTURE_I2C_BUS,0x48,0)<0);CHECK(model_i2c_clear_clocks<=10);
 model_i2c_sda_stuck=0;int data_pin=hex_board_devices_config.i2c[0].sda;
 CHECK(!hex_gpio_open(data_pin,0));CHECK(!hex_gpio_close(data_pin));
 i2c=hex_i2c_open(FIXTURE_I2C_BUS,0x48,0);CHECK(i2c>0);CHECK(!hex_i2c_close(i2c));
#endif
#if defined(NILFRAMEWORK_STM32)
 int adc=hex_adc_open(0);CHECK(adc>0);model_fail_stop=1;CHECK(hex_adc_read(adc)==HX_CLEANUP);CHECK(hex_adc_close(adc)<0);CHECK(hex_gpio_open(FIXTURE_ADC_PIN,0)==HX_BUSY);model_fail_stop=0;CHECK(!hex_adc_close(adc));
 int32_t actual;int pwm=hex_pwm_open(0,0,FIXTURE_PWM_PIN,1000,5000,&actual);CHECK(pwm>0 && actual==1000);CHECK(!hex_pwm_run(pwm,1));model_fail_stop=1;CHECK(hex_pwm_close(pwm)<0);CHECK(hex_gpio_open(FIXTURE_PWM_PIN,0)==HX_BUSY);model_fail_stop=0;CHECK(!hex_pwm_close(pwm));
 int uart=hex_uart_open(0,115200,0,8,1,0,0,256);CHECK(uart>0);model_fail_abort=1;CHECK(hex_uart_close(uart)<0);CHECK(hex_gpio_open(FIXTURE_UART_TX,0)==HX_BUSY);model_fail_abort=0;CHECK(!hex_uart_close(uart));
#endif
 CHECK(!hex_board_deinit());
#if defined(NILFRAMEWORK_STM32)
 CHECK(!model_dma_units && !model_adc_units);
#endif
 return 0;
}
