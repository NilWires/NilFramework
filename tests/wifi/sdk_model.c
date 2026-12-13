#include "nilframework_esp32_wifi.h"
#include "nilframework_wifi.h"
#include "nilframework_netif.h"
#include "nilframework_runtime.h"
#include "esp_wifi.h"
#include <stdalign.h>
static int initialized,errors,fault,list_active,associated,automatic;static int64_t microseconds;
static void (*queued)(void*);static void *queued_argument;static wifi_config_t settings;
struct esp_netif_obj{int marker;};static struct esp_netif_obj station={1};
void wifi_sdk_fault(int n){fault=n;}int wifi_sdk_state(int n){return n==0?(queued!=0):n==1?list_active:automatic;}
static void copy(void *d,const void *s,size_t n){for(size_t i=0;i<n;i++)((uint8_t*)d)[i]=((const uint8_t*)s)[i];}
static esp_err_t policy(int value){if(value!=0 && value!=1)errors++;automatic=value;return ESP_OK;}
static esp_err_t dispatch(void (*job)(void*),void *argument){if(fault==5){fault=0;return ESP_ERR_NO_MEM;}if(queued)errors++;queued=job;queued_argument=argument;return ESP_OK;}
esp_err_t esp_wifi_get_mode(wifi_mode_t *mode){
#ifdef WIFI_UNAVAILABLE
 (void)mode;return ESP_ERR_WIFI_NOT_INIT;
#else
 *mode=WIFI_MODE_STA;return ESP_OK;
#endif
}
esp_err_t esp_wifi_get_config(wifi_interface_t interface,wifi_config_t *out){if(interface!=WIFI_IF_STA)errors++;if(fault==4){fault=0;return ESP_ERR_NO_MEM;}*out=settings;return ESP_OK;}
esp_err_t esp_wifi_set_config(wifi_interface_t interface,wifi_config_t *value){if(interface!=WIFI_IF_STA || value->sta.bssid_set || value->sta.channel || value->sta.threshold.authmode!=WIFI_AUTH_WPA2_PSK || !value->sta.pmf_cfg.required)errors++;const char password[]="12345678";for(unsigned i=0;i<sizeof(password);i++)if(value->sta.password[i]!=(uint8_t)password[i])errors++;settings=*value;return ESP_OK;}
esp_err_t esp_wifi_connect(void){associated=1;return ESP_OK;}
esp_err_t esp_wifi_disconnect(void){associated=0;return ESP_ERR_WIFI_NOT_CONNECT;}
esp_err_t esp_wifi_sta_get_ap_info(wifi_ap_record_t *ap){if(fault==3 || !associated)return ESP_ERR_WIFI_NOT_CONNECT;*ap=(wifi_ap_record_t){0};if(fault==6){ap->ssid[0]='x';}else copy(ap->ssid,settings.sta.ssid,32);return ESP_OK;}
esp_err_t esp_wifi_scan_start(const wifi_scan_config_t *scan,bool block){if(!block || !scan || scan->ssid || scan->bssid || scan->channel || list_active)errors++;list_active=1;return ESP_OK;}
esp_err_t esp_wifi_scan_get_ap_records(uint16_t *count,wifi_ap_record_t *out){if(!list_active || *count!=16)errors++;if(fault==2)return ESP_ERR_NO_MEM;out[0]=(wifi_ap_record_t){.bssid={2,0,0,0,0,1},.ssid="model",.rssi=-54};out[1]=(wifi_ap_record_t){.ssid="other",.rssi=-96};*count=2;list_active=0;return ESP_OK;}
esp_err_t esp_wifi_clear_ap_list(void){if(fault==2)return ESP_ERR_NO_MEM;list_active=0;return ESP_OK;}
esp_err_t esp_wifi_scan_stop(void){return ESP_OK;}
esp_err_t esp_netif_set_hostname(esp_netif_t *netif,const char *name){if(netif!=&station || name[0]!='n' || name[1]!='o' || name[2]!='d' || name[3]!='e' || name[4])errors++;return ESP_OK;}
int64_t esp_timer_get_time(void){return microseconds;}
int64_t hex_clock_ticks(void){return microseconds*10;}
int32_t hex_thread_sleep_ms(int32_t ms){if(ms<0)return -1;microseconds+=(int64_t)ms*1000;if(queued && fault!=1){void (*job)(void*)=queued;void *argument=queued_argument;queued=0;queued_argument=0;job(argument);}return 0;}
int32_t hex_gpio_irq_poll_timed(int32_t *p,int32_t *e,int32_t *g,int64_t *t){(void)p;(void)e;(void)g;(void)t;return 0;}int32_t hex_gpio_irq_dropped(void){return 0;}int32_t hex_gpio_count(void){return 48;}int32_t hex_gpio_close(int32_t p){(void)p;return -1;}
static int net_count(void){return 1;}static int net_read(int i,HexNetifInfo *out){if(i)errors++;*out=(HexNetifInfo){.type=71,.flags=7,.address={192,0,2,10}};return 0;}
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[131072];
void abort(void){__builtin_trap();}
int run_wifi(void){if(!initialized){HexNetifOps netif={net_count,net_read,0};if(hex_netif_init(1,&netif))return 1;HexEspWifiConfig config={.station=&station,.interface_index=0,.connect_timeout_ms=4,.cancel_timeout_ms=4,.set_reconnection=policy,.dispatch=dispatch};int n=hex_esp32_wifi_init(&config);
#ifndef WIFI_UNAVAILABLE
 if(n || hex_esp32_wifi_init(&config)!=-10048)return 1;
#else
 if(n!=-6)return 1;
#endif
 settings=(wifi_config_t){0};settings.sta.threshold.authmode=WIFI_AUTH_WPA2_PSK;settings.sta.pmf_cfg.required=true;initialized=1;}
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=1;size_t baseline=0;
 for(int i=0;i<3;i++){int n=ha_entry(&context);if(n!=255 || context.pending_exception)return 1000+n;if(queued || list_active || errors || fault)return 3;if(context.roots || context.value_roots || context.handles || context.eh_frames)return 4;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 5;if(i && baseline!=stats.allocated_payload_bytes)return 6;baseline=stats.allocated_payload_bytes;}
 context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 7;return 0;
}
