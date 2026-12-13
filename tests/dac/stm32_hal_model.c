#include "nilframework_stm32_dac.h"
#include "nilframework_dac.h"
#include "nilframework_port.h"
#include "nilframework_runtime.h"
#include <stdalign.h>
static DAC_HandleTypeDef unit;static int initialized;
extern int hex_devices_claim_analog(int pin);extern void hex_devices_release_analog(int pin);extern int hex_devices_pin_busy(int pin);
static int port_init(void){HxPortConfig config={.pin_count=16,.allowed={0xffff},.timeout_ms=100,.ports={GPIOA}};for(int i=0;i<HX_BUSES;i++){config.spi[i].sck=config.spi[i].mosi=config.spi[i].miso=-1;config.i2c[i].sda=config.i2c[i].scl=-1;}return hex_port_init(&config);}
/* Unconfigured BSP IRQ/other-peripheral hooks, not replacements for DAC/GPIO HAL. */
uintptr_t hx_irq_lock(int isr){(void)isr;return 0;}void hx_irq_unlock(uintptr_t state,int isr){(void)state;(void)isr;}int hx_port_cleanup(void){return 0;}
int hx_gpio_supported(const HxPortConfig *config,int pin,int mode){return config->ports[pin/16]!=0 && mode==0;}
int hx_gpio_mode(const HxPortConfig *config,int pin,int mode){if(mode!=0)return HX_UNSUPPORTED;GPIO_InitTypeDef gpio={.Pin=1u<<(pin%16),.Mode=GPIO_MODE_INPUT,.Pull=GPIO_NOPULL};HAL_GPIO_Init(config->ports[pin/16],&gpio);return 0;}
int hx_gpio_close(const HxPortConfig *config,int pin){HAL_GPIO_DeInit(config->ports[pin/16],1u<<(pin%16));return 0;}
int hx_gpio_irq(const HxPortConfig *config,int pin,int events,int mode){(void)config;(void)pin;(void)mode;return events?HX_UNSUPPORTED:0;}
int dac_hal_state(int field){if(field==0)return ((DAC->CR&DAC_CR_EN1)?1:0)|((DAC->CR&DAC_CR_EN2)?2:0);if(field==1)return DAC->DHR12R1;if(field==2)return DAC->DHR12R2;if(field==3)return (GPIOA->MODER>>8)&15;return hex_devices_pin_busy(field==4?4:5);}
int dac_hal_other(int action){if(action==6)return hex_gpio_open(4,0);if(action==7)return hex_gpio_close(4);if(action==0)return hex_devices_claim_analog(4);if(action==1){hex_devices_release_analog(4);return 0;}if(action==2)return hex_port_deinit();if(action==3)return port_init();if(action==4){unit.Lock=HAL_LOCKED;return 0;}unit.Lock=HAL_UNLOCKED;return 0;}
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[65536];
void abort(void){__builtin_trap();}
#ifdef DAC_ORIGINAL
volatile int dac_sample_finished,dac_sample_exception,dac_sample_bad,dac_sample_sleeps;
static int64_t ticks;
__attribute__((noinline)) void dac_sample_boundary(void){__asm__ volatile("" ::: "memory");}
int64_t hex_clock_ticks(void){return ticks;}
int32_t hex_thread_sleep_ms(int32_t ms){if(ms!=5)dac_sample_bad++;dac_sample_sleeps++;ticks+=(int64_t)ms*10000;if(dac_sample_sleeps==257)dac_sample_boundary();return 0;}
int *__errno(void){static int value;return &value;}
#endif
int run_dac_hal(void){if(!initialized){if(port_init())return 1;unit=(DAC_HandleTypeDef){.Instance=DAC,.State=HAL_DAC_STATE_READY,.Lock=HAL_UNLOCKED};HexStm32DacRoute routes[2]={{.pin=4,.channel=DAC_CHANNEL_1,.configuration={.DAC_Trigger=DAC_TRIGGER_NONE,.DAC_OutputBuffer=DAC_OUTPUTBUFFER_ENABLE}},{.pin=5,.channel=DAC_CHANNEL_2,.configuration={.DAC_Trigger=DAC_TRIGGER_NONE,.DAC_OutputBuffer=DAC_OUTPUTBUFFER_ENABLE}}};HexStm32DacConfig config={1,&unit,routes,2};routes[0].pin=6;if(hex_stm32_dac_init(&config)!=HEX_DAC_ARGUMENT || hex_dac_count()!=0)return 1;routes[0].pin=4;routes[0].configuration.DAC_Trigger=DAC_TRIGGER_SOFTWARE;if(hex_stm32_dac_init(&config)!=HEX_DAC_ARGUMENT || hex_dac_count()!=0)return 1;routes[0].configuration.DAC_Trigger=DAC_TRIGGER_NONE;if(hex_stm32_dac_init(&config) || hex_stm32_dac_init(&config)!=HEX_DAC_BUSY)return 1;routes[0].pin=6;initialized=1;}
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=1;size_t baseline=0;
#ifdef DAC_ORIGINAL
 int n=ha_entry(&context);dac_sample_finished=1;dac_sample_exception=context.pending_exception!=0;(void)baseline;return n;
#else
 for(int i=0;i<3;i++){int n=ha_entry(&context);if(n!=255 || context.pending_exception)return 1000+n;if(dac_hal_state(0) || hex_devices_pin_busy(4) || hex_devices_pin_busy(5))return 3;if(context.roots || context.value_roots || context.handles || context.eh_frames)return 4;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 5;if(i && baseline!=stats.allocated_payload_bytes)return 6;baseline=stats.allocated_payload_bytes;}
 context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 7;return 0;
#endif
}
