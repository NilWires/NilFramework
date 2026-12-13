#include "nilframework_runtime.h"
#include "nilframework_analog.h"
#include "nilframework_port.h"
#include "analog_sdk.h"
#include <stdalign.h>
static GPIO_TypeDef port;static TIM_HandleTypeDef timer={.Instance=&timer};
static int token,sleeps,boundary,errors,up,down,going_up;static float expected;
extern int32_t legacy_pwm_core_open(int32_t,int32_t,int32_t,int32_t,int32_t*),legacy_pwm_core_sleep(int32_t);
int32_t hex_pwm_controller_open(int32_t chip,int32_t pin,int32_t frequency,int32_t duty,int32_t *actual){int result=legacy_pwm_core_open(chip,pin,frequency,duty,actual);if(result>0)token=result;return result;}
int32_t hex_thread_sleep_ms(int32_t milliseconds){if(milliseconds!=50 || !model_pwm_running(3)){errors++;return -8;}if(going_up){expected+=0.05f;if((double)expected>.95){going_up=0;up=1;}}else{expected-=0.05f;if((double)expected<.10){going_up=1;down=1;}}
 int duty=(int)((double)expected*10000);uint32_t level=(uint32_t)(((uint64_t)(timer.Init.Period+1)*(unsigned)duty+5000)/10000);if(timer.compare[3]!=level || duty<0 || duty>10000){errors++;return -8;}
 if(++sleeps==40){boundary=1;return -8;}return legacy_pwm_core_sleep(milliseconds);}
int legacy_pwm_boundary(void){return boundary && sleeps==40 && up && down && !errors;}
static int setup(void){token=sleeps=boundary=errors=up=down=0;going_up=1;expected=0;HxPortConfig c={.pin_count=32,.allowed={UINT32_MAX},.timeout_ms=10};c.ports[0]=c.ports[1]=&port;for(int i=0;i<2;i++){c.spi[i]=(HxSpiBus){.sck=-1,.mosi=-1,.miso=-1};c.i2c[i]=(HxI2cBus){.sda=-1,.scl=-1};}int e=hex_port_init(&c);if(e<0)return e;
 HexPwmRoute route={.pin=11,.chip=1,.channel=3,.hardware_channel=12,.instance=&timer,.clock_hz=84000000,.alternate=1};HexAnalogConfig config={1,0,0,&route,1,10};return hex_analog_init(&config);}
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[65536];uint16_t task_test_error[128];
void abort(void){__builtin_trap();}
int run_legacy_pwm(void){if(setup()<0 || ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1;context.stress_gc=1;int result=ha_entry(&context);if(context.pending_exception){HaSequence *message=(HaSequence*)ha_exception_message(&context,context.pending_exception);for(int i=0;message && i<message->length && i<127;i++)task_test_error[i]=((uint16_t*)(message+1))[i];return 10000+ha_exception_kind(&context);}if(result!=255)return 1000+result;
 /* Original infinite Main has no Dispose path: explicit test-harness cleanup. */
 if(!legacy_pwm_boundary() || hex_pwm_close(token)<0 || model_pwm_running(3) || hex_gpio_close(12)<0 || hex_analog_deinit()<0 || hex_port_deinit()<0 || model_units())return 2;
 if(context.roots || context.value_roots || context.handles || context.eh_frames)return 3;context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 4;return 0;}
