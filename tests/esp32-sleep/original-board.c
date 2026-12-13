#include "nilframework_port.h"
#include "nilframework_uart.h"
static int64_t started;extern int64_t hex_clock_ticks(void);
int sleep_original_prepare(void){HxPortConfig ports={.pin_count=40,.allowed={UINT32_MAX,255},.timeout_ms=10};for(int i=0;i<2;i++){ports.spi[i]=(HxSpiBus){.sck=-1,.mosi=-1,.miso=-1};ports.i2c[i]=(HxI2cBus){.sda=-1,.scl=-1};}int e=hex_port_init(&ports);if(e<0)return e;HexUartRoute routes[2]={{.unit=0,.tx=1,.rx=3,.rts=-1,.cts=-1},{.unit=1,.tx=17,.rx=16,.rts=-1,.cts=-1}};HexUartConfig config={1,routes,2};started=hex_clock_ticks();return hex_uart_init(&config);}
int sleep_original_verify(void){int64_t elapsed=hex_clock_ticks()-started;return elapsed<50000000 || elapsed>50100000 || hex_uart_count()!=2 || hex_esp32_uart_function(197120,0,0)!=32 || hex_esp32_uart_function(197121,0,0)!=33;}
