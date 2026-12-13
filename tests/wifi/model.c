#include "nilframework_wifi.h"
#include "nilframework_netif.h"
#include "nilframework_runtime.h"
#include <stdalign.h>
static int active,phase,fault,errors,initialized,connected,connect_calls;static int64_t ticks;
void wifi_model_fault(int n){fault=n;}int wifi_model_state(int field){return field==0?active:field==1?errors:connect_calls;}
static int count(void){return 1;}static int interface_index(int i){if(i)errors++;return 1;}
static int equal(const uint8_t *b,int n,const char *s){int i=0;while(s[i]){if(i>=n || b[i]!=(uint8_t)s[i])return 0;i++;}return i==n;}
void wifi_model_prepare(int n){connected=n;fault=0;}
static int connect(int i,const uint8_t *ssid,int sn,const uint8_t *password,int pn,int reconnection){if(i || !equal(ssid,sn,"model") || reconnection<0 || reconnection>1)errors++;if(fault==1){fault=0;return 7;}connect_calls++;connected=equal(password,pn,"secret");return connected?3:1;}
static int disconnect(int i){if(i)errors++;connected=0;return 0;}
static int start(int i){if(i || active)errors++;if(fault==5){fault=0;return -10050;}active=1;phase=0;return 0;}
static int poll(int i){if(i || !active)errors++;if(fault==6){fault=0;return -10050;}return ++phase>=2;}
static int read_scan(int i,HexWifiNetwork *out,int capacity){if(i || !active || phase<2 || capacity!=16)errors++;out[0]=(HexWifiNetwork){.bssid={2,0,0,0,0,1},.ssid={'m','o','d','e','l'},.ssid_length=5,.rssi=-54};out[1]=(HexWifiNetwork){.ssid={'o','t','h','e','r'},.ssid_length=5,.rssi=-96};active=0;if(fault==2){fault=0;out[0].ssid_length=33;}return 2;}
static int cancel(int i){if(i)errors++;if(fault==3){fault=0;return -10055;}active=0;return 0;}
static int name(int i,const uint8_t *b,int n){if(i || !equal(b,n,"node"))errors++;return 0;}
static int net_count(void){return 2;}
static int net_read(int i,HexNetifInfo *out){*out=(HexNetifInfo){.type=i?71:6,.flags=i?(connected?7:6):1};if(i==0 || (connected && fault!=7)){out->address[0]=192;out->address[2]=2;out->address[3]=10;}return 0;}
static int net_configure(int i,int op,const uint8_t *data,int n){(void)data;(void)n;if(i!=1 || op!=1)errors++;return 0;}
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[131072];
static HaHandle pressure_handles[128];static HaType pressure_types[128];static unsigned pressure_count;
void wifi_model_pressure(int32_t budget){if(pressure_count || budget<0 || ha_collect(&context)!=HA_OK)__builtin_trap();for(unsigned i=0;i<128;i++){HaHeapStats stats;if(ha_heap_stats(&context,&stats)!=HA_OK)__builtin_trap();if(stats.free_payload_bytes<=(size_t)budget || stats.largest_free_payload_bytes<sizeof(HaObject))return;size_t bytes=stats.free_payload_bytes-(size_t)budget;if(bytes>stats.largest_free_payload_bytes)bytes=stats.largest_free_payload_bytes;if(bytes<sizeof(HaObject))return;pressure_types[i]=(HaType){HA_RUNTIME_ABI,(uint32_t)bytes,0,0,HA_TYPE_FIXED,0,0};HaObject *o=ha_alloc(&context,&pressure_types[i]);if(!o || ha_handle_acquire(&context,&pressure_handles[i],o)!=HA_OK)__builtin_trap();pressure_count++;}__builtin_trap();}
void wifi_model_unpressure(void){while(pressure_count)if(ha_handle_release(&context,&pressure_handles[--pressure_count])!=HA_OK)__builtin_trap();if(ha_collect(&context)!=HA_OK)__builtin_trap();}
void abort(void){__builtin_trap();}
int64_t hex_clock_ticks(void){return ticks;}
int32_t hex_thread_sleep_ms(int32_t ms){if(ms<0)return -1;ticks+=(int64_t)ms*10000;return 0;}
int32_t hex_gpio_irq_poll_timed(int32_t *p,int32_t *e,int32_t *g,int64_t *t){(void)p;(void)e;(void)g;(void)t;return 0;}
int32_t hex_gpio_irq_dropped(void){return 0;}int32_t hex_gpio_count(void){return 48;}int32_t hex_gpio_close(int32_t p){(void)p;return -1;}
int run_wifi(void){
#ifndef WIFI_UNAVAILABLE
 if(!initialized){HexNetifOps netif={net_count,net_read,net_configure};if(hex_netif_init(1,&netif))return 1;HexWifiOps ops={count,interface_index,connect,disconnect,start,poll,read_scan,cancel,name};if(hex_wifi_init(1,&ops) || hex_wifi_init(1,&ops)!=-10048)return 1;initialized=1;}
#else
 (void)net_count;(void)net_read;(void)net_configure;(void)initialized;(void)count;(void)interface_index;(void)connect;(void)disconnect;(void)start;(void)poll;(void)read_scan;(void)cancel;(void)name;
#endif
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=1;size_t baseline=0;
 for(int i=0;i<3;i++){int n=ha_entry(&context);if(n!=255 || context.pending_exception)return 1000+n;if(active || errors || fault)return 3;if(context.roots || context.value_roots || context.handles || context.eh_frames)return 4;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 5;if(i && baseline!=stats.allocated_payload_bytes)return 6;baseline=stats.allocated_payload_bytes;}
 context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 7;return 0;
}
