#include "nilframework_stm32_hal.h"
#include "nilframework_stm32_utilities.h"
#include "nilframework_runtime.h"
#include <stdalign.h>
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[65536];
#if defined(HAL_RTC_MODULE_ENABLED)
static RTC_HandleTypeDef handle;
#endif
static int initialized,errors;
int32_t hex_thread_sleep_ms(int32_t ms){(void)ms;errors++;return -6;}
void abort(void){__builtin_trap();}
int run_utilities(void){
 if(!initialized){*(volatile uint32_t*)(UID_BASE+0)=UINT32_C(0x11223344);*(volatile uint32_t*)(UID_BASE+4)=UINT32_C(0x55667788);*(volatile uint32_t*)(UID_BASE+8)=UINT32_C(0x99AABBCC);DBGMCU->IDCODE=UINT32_C(0x10000413);uint8_t data[12];if(hex_stm32_unique_id(0,12)!=-2 || hex_stm32_unique_id(data,11)!=-2 || hex_stm32_backup_size()!=-6)return 1;
#if defined(HAL_RTC_MODULE_ENABLED) && !defined(BACKUP_UNAVAILABLE)
 handle.Instance=RTC;HexStm32BackupConfig config={1,&handle,20};if(hex_stm32_backup_init(&config)!=-2)return 2;handle.State=HAL_RTC_STATE_READY;config.register_count=21;if(hex_stm32_backup_init(&config)!=-2)return 3;config.register_count=20;config.version=0;if(hex_stm32_backup_init(&config)!=-2)return 4;config.version=1;if(hex_stm32_backup_init(&config)!=0 || hex_stm32_backup_init(&config)!=-3)return 5;config.register_count=1;if(hex_stm32_backup_size()!=80)return 6;
 uint32_t saved=RTC->BKP19R;if(hex_stm32_backup_write(UINT32_MAX,data,1)!=-2 || hex_stm32_backup_write(79,data,2)!=-2 || hex_stm32_backup_write(0,0,1)!=-2 || hex_stm32_backup_read(0,data,-1)!=-2 || RTC->BKP19R!=saved)return 7;
#elif defined(HAL_RTC_MODULE_ENABLED)
 (void)handle;
#endif
 initialized=1;}
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 8;context.stress_gc=1;size_t baseline=0;for(int i=0;i<3;i++){int n=ha_entry(&context);if(n!=255 || context.pending_exception)return 1000+n;if(errors || context.roots || context.value_roots || context.handles || context.eh_frames)return 9;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 10;if(i && baseline!=stats.allocated_payload_bytes)return 11;baseline=stats.allocated_payload_bytes;}context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 12;return 0;}
