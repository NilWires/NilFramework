#include "nilframework_sdcard.h"
#include "../native-events/model.c"
static int fault,active[3],mounted[3],opens,closes;static HexSdCardConfig last;
void sd_model_fault(int value){fault=value;}
int sd_model_config(int field){switch(field){case 0:return last.slot;case 1:return last.interface;case 2:return last.width;case 3:return last.bus;case 4:return last.chip_select;default:return -1;}}
static int sd_open(const HexSdCardConfig *config,uintptr_t *handle){last=*config;if(active[config->slot])return -3;active[config->slot]=1;*handle=(uintptr_t)config->slot+1;opens++;if(fault==1 || fault==5){if(fault==1)fault=0;return -8;}return 0;}
static int sd_mount(uintptr_t handle){int index=(int)handle-1;if(index<0 || index>2 || !active[index] || mounted[index])__builtin_trap();if(fault==2){fault=0;return -8;}mounted[index]=1;return 0;}
static int sd_unmount(uintptr_t handle){int index=(int)handle-1;if(index<0 || index>2 || !active[index] || !mounted[index])__builtin_trap();if(fault==3){fault=0;return -8;}mounted[index]=0;return 0;}
static int sd_close(uintptr_t handle){int index=(int)handle-1;if(index<0 || index>2 || !active[index] || mounted[index])__builtin_trap();if(fault==4 || fault==5){fault=0;return -8;}active[index]=0;closes++;return 0;}
static const HexSdCardOps sd_ops={3,sd_open,sd_mount,sd_unmount,sd_close};
#define CHECK(x) do{if(!(x))return __LINE__;}while(0)
static int contracts(void){HexSdCardOps copy=sd_ops;CHECK(hex_sdcard_init(0,&copy)==-2 && hex_sdcard_init(1,0)==-2);CHECK(hex_sdcard_open(0,0,0,0,0)==-6);CHECK(hex_sdcard_init(1,&copy)==0);copy.open=0;CHECK(hex_sdcard_init(1,&sd_ops)==-3);CHECK(hex_sdcard_open(3,0,0,0,0)==-2 && hex_sdcard_open(0,1,2,0,0)==-2 && hex_sdcard_open(0,2,0,0,1)==-2);int a=hex_sdcard_open(0,0,0,0,0),b=hex_sdcard_open(1,1,4,0,0),c=hex_sdcard_open(2,2,0,1,22);CHECK(a>0 && b>a && c>b);CHECK(hex_sdcard_open(0,0,0,0,0)==-3);CHECK(hex_sdcard_mount(a)==0 && hex_sdcard_mount(a)==-3 && hex_sdcard_state(a)==1 && hex_sdcard_close(a)==-3);CHECK(hex_sdcard_unmount(a)==0 && hex_sdcard_unmount(a)==-3 && hex_sdcard_close(a)==0 && hex_sdcard_state(a)==-4 && hex_sdcard_close(a)==-4);CHECK(hex_sdcard_close(b)==0 && hex_sdcard_close(c)==0);fault=5;CHECK(hex_sdcard_open(0,0,0,0,0)==-11);a=hex_sdcard_open(0,0,0,0,0);CHECK(a>c && hex_sdcard_close(a)==0);CHECK(opens==closes);return 0;}
int run_sdcard(void){if(!initialized){
#ifndef SD_MODEL_UNAVAILABLE
 int result=contracts();if(result)return 10000+result;
#else
 (void)contracts;
#endif
 initialized=1;}if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1;context.stress_gc=1;size_t baseline=0;for(int i=0;i<3;i++){int result=ha_entry(&context);if(result!=255 || context.pending_exception)return 1000+result;if(opens!=closes || active[0] || active[1] || active[2] || context.roots || context.value_roots || context.handles || context.eh_frames)return 2;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 3;if(i && stats.allocated_payload_bytes!=baseline)return 4;baseline=stats.allocated_payload_bytes;}context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 5;return 0;}
