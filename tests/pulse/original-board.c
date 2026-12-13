#include "nilframework_port.h"
#include "nilframework_analog.h"
#include "analog_sdk.h"
extern int64_t hex_clock_ticks(void);
static int reads_pwm,reads_encoder,errors,pwm_token;static int64_t started,last;
int64_t pulse_original_now(void){return hex_clock_ticks();}
void pulse_original_observe(int pin,int reset,int64_t count,int64_t now){if(now<last)errors++;last=now;if(pin==26){int expected=reads_pwm<20?reads_pwm:reads_pwm==20?20:reads_pwm-21;if(count!=expected || reset!=(reads_pwm==20) || !model_pwm_running(0) || ledc_get_freq(0,0)!=1)errors++;reads_pwm++;}else if(pin==12){int phase=reads_encoder%4;int expected=phase<=2?phase:4-phase;if(count!=expected || reset || model_pwm_running(0))errors++;reads_encoder++;}else errors++;}
int pulse_original_prepare(void){reads_pwm=reads_encoder=errors=0;last=0;started=hex_clock_ticks();HxPortConfig c={.pin_count=40,.allowed={UINT32_MAX,255},.timeout_ms=10};for(int i=0;i<2;i++){c.spi[i]=(HxSpiBus){.sck=-1,.mosi=-1,.miso=-1};c.i2c[i]=(HxI2cBus){.sda=-1,.scl=-1};}int e=hex_port_init(&c);if(e<0)return e;HexPwmRoute pwm={.pin=27,.chip=0,.channel=0,.hardware_channel=0};HexAnalogConfig config={1,0,0,&pwm,1,10};return hex_analog_init(&config);}
int pulse_original_finish(void){int64_t elapsed=hex_clock_ticks()-started;if(errors || reads_pwm!=41 || reads_encoder!=20 || model_pwm_running(0) || elapsed<600000000 || elapsed>601000000)return 1;
 /* Original Main stops but does not Dispose its sole PWM channel. No other
    analog opens occur in this fixture: its monotonic token is known exactly.
    The harness releases it explicitly after observing all original work. */
 if(hex_pwm_close(++pwm_token)<0 || hex_analog_deinit()<0 || hex_port_deinit()<0)return 2;return 0;}
