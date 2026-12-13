#include "nilframework_rmt.h"
#include "nilframework_runtime.h"
#include <stdalign.h>
/* Waveform fixtures, not RMT hardware or a complete ESP-IDF emulator. */
static int active[2],running[2],token[2],transfers,receives,sleeps,queued,errors;
static int open_rmt(const int32_t *c,uintptr_t *out){int i=c[0]?1:0;if(active[i])return -3;
#ifdef RMT_ORIGINAL_ULTRASONIC
 if(c[1]!=(i?9:10) || c[2]!=1000000 || (i && (c[13]!=50 || c[14]!=30000000 || c[15]!=60)))return -8;
#else
 if(i || c[1]!=18 || c[2]!=10000000 || c[3]!=1)return -8;
#endif
 active[i]=1;*out=(uintptr_t)(i+1);return 0;}
static int close_rmt(uintptr_t h){int i=(int)h-1;if(i<0 || i>1 || !active[i])return -4;active[i]=running[i]=0;return 0;}
static uint32_t u32(const uint8_t *p){return (uint32_t)p[0]|(uint32_t)p[1]<<8|(uint32_t)p[2]<<16|(uint32_t)p[3]<<24;}
static int send_rmt(uintptr_t h,const uint8_t *p,int n,int wait){if(h!=1 || !active[0] || !wait)return -8;
#ifdef RMT_ORIGINAL_ULTRASONIC
 if(n!=4 || u32(p)!=0x800a || !running[1])return -8;queued=1;
#else
 if(n!=24580)return -8;/* 256 RGB pixels and one reset symbol. */
 int lit=transfers%16,colour=(transfers/16)%3;for(int pixel=0;pixel<256;pixel++)for(int component=0;component<3;component++)for(int bit=0;bit<8;bit++){int value=pixel%16==lit && component==(colour==0?1:colour==1?0:2);uint32_t expected=value?UINT32_C(0x00038009):UINT32_C(0x00098003);if(u32(p+4*(pixel*24+component*8+bit))!=expected){errors++;return -8;}}if(u32(p+24576)!=UINT32_C(0x00fa00fa))return -8;
#endif
 transfers++;return 0;}
static int start_rmt(uintptr_t h,int start){if(h!=2 || !active[1] || running[1]==start)return -8;running[1]=start;return 0;}
static int receive_rmt(uintptr_t h,uint8_t *data,int capacity,int timeout,int *bytes){if(h!=2 || !active[1] || !running[1] || capacity!=400 || timeout!=-1)return -8;receives++;*bytes=0;if(queued){data[0]=0x44;data[1]=0x82;data[2]=data[3]=0;queued=0;*bytes=4;}return 0;}
static int idle_rmt(uintptr_t h){return h==1 && active[0]?1:-4;}
static int change_rmt(uintptr_t h,const int32_t *config){(void)h;(void)config;return -6;}
extern int32_t rmt_model_core_open(const int32_t *,int32_t);
int32_t hex_rmt_open(const int32_t *config,int32_t count){int result=rmt_model_core_open(config,count);if(result>0)token[config[0]?1:0]=result;return result;}
int64_t hex_clock_ticks(void){return 0;}
int32_t hex_thread_sleep_ms(int32_t ms){sleeps++;
#ifdef RMT_ORIGINAL_ULTRASONIC
 return ms==2000?-8:0;
#else
 return ms==10 && sleeps<48?0:-8;
#endif
}
static HaContext context;alignas(max_align_t)static uint8_t arena[262144];extern void ha_entry(HaContext *);void abort(void){__builtin_trap();}
int run_original_rmt(void){static int initialized;if(!initialized){HexRmtOps ops={2,open_rmt,close_rmt,send_rmt,start_rmt,receive_rmt,idle_rmt,change_rmt};if(hex_rmt_init(1,&ops))return 1;initialized=1;}if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;size_t baseline=0;
 for(int entry=0;entry<3;entry++){if(active[0] || active[1] || running[0] || running[1])return 3;token[0]=token[1]=transfers=receives=sleeps=errors=queued=0;ha_entry(&context);
#ifdef RMT_ORIGINAL_ULTRASONIC
 /* The original catches the finite sleep boundary, then reaches infinite sleep. */
 if(ha_exception_kind(&context)!=HA_EX_NOT_SUPPORTED || transfers!=1 || receives!=1 || sleeps!=1 || running[1])return 4;
#else
 /* A complete red/green/blue cycle (48 frames) completes before the explicit sleep boundary. */
 if(ha_exception_kind(&context)!=HA_EX_INVALID_OPERATION || transfers!=48 || sleeps!=48)return 5;
#endif
 ha_exception_clear(&context);for(int i=0;i<2;i++)if(token[i] && hex_rmt_close(token[i]))return 6;if(active[0] || active[1] || errors || context.roots || context.value_roots || context.handles || context.eh_frames)return 7;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 8;if(entry && stats.allocated_payload_bytes!=baseline)return 9;baseline=stats.allocated_payload_bytes;
 }context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 10;return 0;}
