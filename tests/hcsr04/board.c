#define gpio_put fixture_gpio_put
#define gpio_get fixture_gpio_get
#define time_us_64 fixture_time_us_64
#define sleep_ms fixture_sleep_ms
#include "../analog/board.c"
#undef gpio_put
#undef gpio_get
#undef time_us_64
#undef sleep_ms
static int scenario,pulse_us,echo_pin=17;
static unsigned triggers,sleep_calls,last_sleep_ms;
static bool high,armed;
static uint64_t echo_begin,echo_end,previous_trigger,trigger_spacing;
void hcsr_configure(int mode,int width,int single){scenario=mode;pulse_us=width;echo_pin=single?16:17;triggers=0;armed=high=false;previous_trigger=trigger_spacing=0;sleep_calls=0;}
int hcsr_triggers(void){return (int)triggers;}
int hcsr_spacing(void){return (int)trigger_spacing;}
int hcsr_sleep_count(void){return (int)sleep_calls;}
int hcsr_last_sleep(void){return (int)last_sleep_ms;}
uint64_t time_us_64(void){now+=scenario?100:1;return now;}
void sleep_ms(uint32_t milliseconds){sleep_calls++;last_sleep_ms=milliseconds;fixture_sleep_ms(milliseconds);}
void gpio_put(uint pin,bool value){
 fixture_gpio_put(pin,value);
 if(pin!=16)return;
 if(value)high=true;
 else if(high){high=false;armed=true;echo_begin=now+5;echo_end=echo_begin+(unsigned)pulse_us;if(triggers)trigger_spacing=now-previous_trigger;previous_trigger=now;triggers++;}
}
bool gpio_get(uint pin){
 if((int)pin!=echo_pin || pins[pin].output)return fixture_gpio_get(pin);
 now+=scenario?100:1;
 if(!armed || scenario==1)return false;
 return now>=echo_begin && (scenario==2 || now<echo_end);
}
