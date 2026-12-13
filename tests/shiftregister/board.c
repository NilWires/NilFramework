#define gpio_put fixture_gpio_put
#define HA_SPI_MODEL_WIRE_CAPACITY 4096
#include "../analog/board.c"
#undef gpio_put
static unsigned trace_count;
static int trace_pin[2048],trace_value[2048];
void shift_trace_reset(void){trace_count=0;wire_count=0;}
int shift_trace_count(void){return (int)trace_count;}
int shift_trace_pin(int index){return index>=0 && (unsigned)index<trace_count?trace_pin[index]:-1;}
int shift_trace_value(int index){return index>=0 && (unsigned)index<trace_count?trace_value[index]:-1;}
int shift_spi_count(void){return (int)wire_count;}
int shift_spi_byte(int index){return index>=0 && (unsigned)index<wire_count?wire[index]:-1;}
void gpio_put(uint pin,bool value){
 if(trace_count>=2048)__builtin_trap();
 trace_pin[trace_count]=(int)pin;trace_value[trace_count]=value;trace_count++;
 fixture_gpio_put(pin,value);
}
