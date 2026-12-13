#include "nilframework_onewire.h"
#include "nilframework_runtime.h"
#include <stdalign.h>
static int count,used,fault,errors,active,phase,position,command,raw_index,initialized,opens,resets,searches,rom_reads;
static uint8_t roms[4][8];
static uint8_t crc(const uint8_t *p){unsigned c=0;for(int i=0;i<7;i++){unsigned v=p[i];for(int b=0;b<8;b++){unsigned mix=(c^v)&1;c>>=1;if(mix)c^=0x8c;v>>=1;}}return (uint8_t)c;}
void ow_model_mode(int n){if(used){errors++;return;}count=n==5?1:n;for(int i=0;i<4;i++){for(int j=0;j<8;j++)roms[i][j]=0;roms[i][0]=0x28;roms[i][1]=(uint8_t)(i*17+2);roms[i][3]=(uint8_t)(i+1);roms[i][7]=crc(roms[i]);}if(n==5)roms[0][7]^=1;}
void ow_model_fault(int n){fault=n;}int ow_model_state(void){return used;}
static int open_bus(uintptr_t *out){if(used){errors++;return -3;}if(fault==1){fault=0;return -8;}opens++;used=1;*out=123;if(fault==2 || fault==3){int n=fault;if(n==2)fault=0;return -8;}return 0;}
static int close_bus(uintptr_t h){if(h!=123 || !used){errors++;return -8;}if(fault==3 || fault==7)return -8;used=0;return 0;}
static int reset_bus(uintptr_t h){if(h!=123 || !used){errors++;return -8;}if(fault==4)return 2;resets++;active=(1<<count)-1;phase=position=command=raw_index=0;return count!=0;}
static int touch_byte(uintptr_t h,int value){if(h!=123 || !used){errors++;return -8;}if(fault==6)return 256;if(value==0xf0 || value==0xec){searches++;command=value;active=(1<<count)-1;if(value==0xec)active&=5;phase=position=0;return value;}if(value==0x33){command=value;raw_index=0;return value;}if(command==0x33 && value==255){rom_reads++;if(raw_index>=8)return 255;int b=255;for(int i=0;i<count;i++)b&=roms[i][raw_index];raw_index++;return b;}return value;}
static int touch_bit(uintptr_t h,int value){if(h!=123 || !used){errors++;return -8;}if(fault==5)return 2;if(fault==8)return -7;if((command!=0xf0 && command!=0xec) || position>=64){errors++;return -8;}int any_zero=0,any_one=0;for(int i=0;i<count;i++)if(active&(1<<i)){int b=(roms[i][position>>3]>>(position&7))&1;if(b)any_one=1;else any_zero=1;}
 if(phase==0){phase=1;return !any_zero;}if(phase==1){phase=2;return !any_one;}for(int i=0;i<count;i++)if(((roms[i][position>>3]>>(position&7))&1)!=value)active&=~(1<<i);phase=0;position++;return value;}
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[65536];
static HaHandle pressure_handles[128];static HaType pressure_types[128];static unsigned pressure_count;
void ow_model_pressure(int32_t budget){if(pressure_count || budget<0 || ha_collect(&context)!=HA_OK)__builtin_trap();for(unsigned i=0;i<128;i++){HaHeapStats stats;if(ha_heap_stats(&context,&stats)!=HA_OK)__builtin_trap();if(stats.free_payload_bytes<=(size_t)budget || stats.largest_free_payload_bytes<sizeof(HaObject))return;size_t bytes=stats.free_payload_bytes-(size_t)budget;if(bytes>stats.largest_free_payload_bytes)bytes=stats.largest_free_payload_bytes;if(bytes<sizeof(HaObject))return;pressure_types[i]=(HaType){HA_RUNTIME_ABI,(uint32_t)bytes,0,0,HA_TYPE_FIXED,0,0};HaObject *o=ha_alloc(&context,&pressure_types[i]);if(!o || ha_handle_acquire(&context,&pressure_handles[i],o)!=HA_OK)__builtin_trap();pressure_count++;}__builtin_trap();}
void ow_model_unpressure(void){while(pressure_count)if(ha_handle_release(&context,&pressure_handles[--pressure_count])!=HA_OK)__builtin_trap();if(ha_collect(&context)!=HA_OK)__builtin_trap();}
void ow_original_prepare(void){ow_model_mode(1);resets=searches=rom_reads=0;}
/* Only the original scenario uses this hook: one successful open per entry,
   no partial opens. Native acquisition count therefore equals the core token.
   Main intentionally leaves its lease live at Sleep(Infinite); the test harness
   explicitly releases that lease after observing its full finite prefix. */
int ow_original_finish(void){if(!used || resets!=3 || searches!=2 || rom_reads!=8 || errors)return 1;return hex_onewire_close(opens);}
void abort(void){__builtin_trap();}
int32_t hex_thread_sleep_ms(int32_t ms){(void)ms;errors++;return -6;}
int run_onewire(void){
#ifndef OW_UNAVAILABLE
 if(!initialized){HexOneWireOps value={open_bus,reset_bus,touch_bit,touch_byte,close_bus};if(hex_onewire_init(0,&value)!=-2 || hex_onewire_init(1,0)!=-2 || hex_onewire_init(1,&value) || hex_onewire_init(1,&value)!=-3)return 1;initialized=1;}
#else
 (void)initialized;(void)open_bus;(void)reset_bus;(void)touch_bit;(void)touch_byte;(void)close_bus;
#endif
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=1;size_t baseline=0;for(int i=0;i<3;i++){int n=ha_entry(&context);if(n!=255 || context.pending_exception)return 1000+n;if(used || errors || context.roots || context.value_roots || context.handles || context.eh_frames)return 3;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 4;if(i && baseline!=stats.allocated_payload_bytes)return 5;baseline=stats.allocated_payload_bytes;}context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 6;return 0;}
