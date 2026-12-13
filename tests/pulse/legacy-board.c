#include "nilframework_port.h"
#include "nilframework_pulse.h"
#ifdef PULSE_LEGACY_ORIGINAL
#include "nilframework_analog.h"
#include "analog_sdk.h"
static int counter_token,pwm_token,sleeps,boundary,reads,errors,pwm_running,frequency;static int64_t active_ticks,pwm_started,last;
extern int32_t pulse_legacy_core_open_gpio(int32_t),pulse_legacy_core_sleep(int32_t),pulse_legacy_core_pwm_run(int32_t,int32_t);
extern int32_t pulse_legacy_core_pwm_open(int32_t,int32_t,int32_t,int32_t,int32_t*);
extern int64_t hex_clock_ticks(void);
int64_t pulse_legacy_now(void){return hex_clock_ticks();}
int32_t hex_pulse_open_gpio(int32_t pin){int token=pulse_legacy_core_open_gpio(pin);if(token>0)counter_token=token;return token;}
int32_t hex_pwm_controller_open(int32_t chip,int32_t pin,int32_t hz,int32_t duty,int32_t *actual){int token=pulse_legacy_core_pwm_open(chip,pin,hz,duty,actual);if(token>0){pwm_token=token;frequency=*actual;}return token;}
int32_t hex_pwm_run(int32_t token,int32_t running){int e=pulse_legacy_core_pwm_run(token,running);if(e<0)return e;int64_t now=pulse_legacy_now();if(pwm_running && !running)active_ticks+=now-pwm_started;if(!pwm_running && running)pwm_started=now;pwm_running=running;return e;}
int32_t hex_thread_sleep_ms(int32_t milliseconds){if(milliseconds!=1000){errors++;return -8;}if(++sleeps==4){boundary=1;return -8;}return pulse_legacy_core_sleep(milliseconds);}
int pulse_legacy_boundary(void){return boundary && sleeps==4 && reads==7 && !errors;}
int64_t pulse_legacy_total(int polarity,int64_t now){int64_t elapsed=active_ticks+(pwm_running?now-pwm_started:0);return elapsed*frequency*(polarity==0?2:1)/10000000;}
void pulse_legacy_observe(int reset,int64_t count,int64_t now){const int expected[]={0,2468,2468,1234,1234,1234,1234};if(reads>=7 || count!=expected[reads] || reset!=(reads==2 || reads==4 || reads==6) || now<last)errors++;last=now;reads++;}
#endif
int pulse_legacy_prepare(void){
#ifdef PULSE_LEGACY_ORIGINAL
 counter_token=pwm_token=sleeps=boundary=reads=errors=pwm_running=frequency=0;active_ticks=pwm_started=last=0;
#endif
 HxPortConfig c={.pin_count=40,.allowed={UINT32_MAX,255},.timeout_ms=10};for(int i=0;i<2;i++){c.spi[i]=(HxSpiBus){.sck=-1,.mosi=-1,.miso=-1};c.i2c[i]=(HxI2cBus){.sda=-1,.scl=-1};}int e=hex_port_init(&c);if(e<0)return e;
#ifdef PULSE_LEGACY_ORIGINAL
 HexPwmRoute pwm={.pin=18,.chip=0,.channel=0,.hardware_channel=0};HexAnalogConfig analog={1,0,0,&pwm,1,10};return hex_analog_init(&analog);
#else
 return 0;
#endif
}
int pulse_legacy_finish(void){
#ifdef PULSE_LEGACY_ORIGINAL
 /* Upstream infinite Main has no Dispose path. Explicit harness cleanup after
    the verified prefix; these are captured real published tokens, not guesses. */
 if(!pulse_legacy_boundary() || hex_pulse_close(counter_token)<0 || hex_pwm_close(pwm_token)<0 || model_pwm_running(0) || hex_gpio_close(5)<0 || hex_analog_deinit()<0)return -8;
#endif
 return hex_port_deinit();}
int pulse_legacy_native_guard(int pin){if(hex_gpio_close(pin)>=0 || hex_gpio_mode(pin,3)>=0 || hex_gpio_write(pin,1)>=0 || hex_gpio_irq_configure(pin,1)>=0 || hex_pulse_gpio_recover(pin)!=-3)return 1;return hex_gpio_read(pin)<0?2:0;}
