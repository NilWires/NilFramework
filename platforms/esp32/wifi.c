#include "nilframework_esp32_wifi.h"
#include "nilframework_wifi.h"
#include "nilframework_netif.h"
#include "esp_wifi.h"
#include "esp_timer.h"
#include <stdatomic.h>
#include <stddef.h>
static HexEspWifiConfig config;static int installed;
/* Worker writes results/cleanup only before release-publishing state 3.
   Owner never clears/reuses storage until it acquires that completion. */
static atomic_int state,cancel_requested;
static HexWifiNetwork results[16];static int result_count,result_error,cleanup_pending;
extern int32_t hex_thread_sleep_ms(int32_t);
static int error(esp_err_t e){if(e==ESP_OK)return 0;if(e==ESP_ERR_NO_MEM)return -10055;if(e==ESP_ERR_NOT_SUPPORTED || e==ESP_ERR_WIFI_NOT_INIT || e==ESP_ERR_WIFI_NOT_STARTED)return -6;if(e==ESP_ERR_INVALID_ARG)return -10022;if(e==ESP_ERR_WIFI_STATE)return -10048;if(e==ESP_ERR_WIFI_TIMEOUT)return -10060;return -10050;}
static void copy(void *out,const void *in,size_t n){uint8_t *d=out;const uint8_t *s=in;for(size_t i=0;i<n;i++)d[i]=s[i];}
static void wipe(void *out,size_t n){volatile uint8_t *p=out;for(size_t i=0;i<n;i++)p[i]=0;}
static int count(void){return 1;}
static int interface_index(int index){(void)index;return config.interface_index;}
/* One connect request at a time: what it asked for and when. */
static uint8_t wanted[32];static int wanted_length;static int64_t connect_started;
static int connect_begin(int index,const uint8_t *ssid,int sn,const uint8_t *password,int pn,int reconnection){
 (void)index;esp_err_t e=config.set_reconnection(0);if(e!=ESP_OK)return error(e);
 wifi_config_t settings={0}; e=esp_wifi_get_config(WIFI_IF_STA,&settings);if(e!=ESP_OK){wipe(&settings,sizeof(settings));return error(e);}
 /* Preserve BSP security threshold and PMF policy; replace only station route
    and credentials, not authentication requirements or SDK storage mode. */
 wipe(settings.sta.ssid,sizeof(settings.sta.ssid));wipe(settings.sta.password,sizeof(settings.sta.password));copy(settings.sta.ssid,ssid,(size_t)sn);copy(settings.sta.password,password,(size_t)pn);settings.sta.bssid_set=false;settings.sta.channel=0;
 e=esp_wifi_set_config(WIFI_IF_STA,&settings);wipe(&settings,sizeof(settings));if(e!=ESP_OK)return error(e);
 e=config.set_reconnection(reconnection==0);if(e!=ESP_OK)return error(e);
 if((e=esp_wifi_connect())!=ESP_OK)return error(e);
 copy(wanted,ssid,(size_t)sn);wanted_length=sn;connect_started=esp_timer_get_time();return 0;
}
/* 0 while the driver is still trying, otherwise 1 + connection status. */
static int connect_poll(int index){
 (void)index;int expired=esp_timer_get_time()-connect_started>=(int64_t)config.connect_timeout_ms*1000;
 if(config.link_state){
  /* The BSP follows the driver's events: no polling of the driver while it is busy. */
  int link=config.link_state();
  if(link<0)return 1-link;
  if(link==0)return expired?5:0;
 }
 wifi_ap_record_t ap;esp_err_t e=esp_wifi_sta_get_ap_info(&ap);
 if(e==ESP_OK){int n=0;while(n<32 && ap.ssid[n])n++;if(n==wanted_length){int equal=1;for(int i=0;i<n;i++)if(ap.ssid[i]!=wanted[i])equal=0;if(equal)return 4;}}
 else if(e!=ESP_ERR_WIFI_NOT_CONNECT)return error(e);
 return expired?5:0;
}
static int connect_station(int index,const uint8_t *ssid,int sn,const uint8_t *password,int pn,int reconnection){
 int e=connect_begin(index,ssid,sn,password,pn,reconnection);if(e<0)return e;
 for(;;){e=connect_poll(index);if(e)return e<0?e:e-1;if(hex_thread_sleep_ms(config.link_state?20:1)<0)return -10050;}
}
static int disconnect_station(int index){(void)index;esp_err_t e=config.set_reconnection(0);if(e!=ESP_OK)return error(e);e=esp_wifi_disconnect();return e==ESP_ERR_WIFI_NOT_CONNECT?0:error(e);}
static void scan_job(void *argument){
 (void)argument;atomic_store_explicit(&state,2,memory_order_release);result_count=0;result_error=0;cleanup_pending=0;
 if(!atomic_load_explicit(&cancel_requested,memory_order_acquire)){
  wifi_scan_config_t scan={0};esp_err_t e=esp_wifi_scan_start(&scan,true);cleanup_pending=1;
  if(e==ESP_OK && !atomic_load_explicit(&cancel_requested,memory_order_acquire)){
   wifi_ap_record_t records[16];uint16_t n=16;e=esp_wifi_scan_get_ap_records(&n,records);
   if(e==ESP_OK){if(n>16)result_error=-10014;else{result_count=n;for(int i=0;i<n;i++){results[i]=(HexWifiNetwork){0};copy(results[i].bssid,records[i].bssid,6);while(results[i].ssid_length<32 && records[i].ssid[results[i].ssid_length])results[i].ssid_length++;copy(results[i].ssid,records[i].ssid,results[i].ssid_length);results[i].rssi=records[i].rssi;}cleanup_pending=0;}}
  }
  if(e!=ESP_OK)result_error=error(e);
  if(cleanup_pending){e=esp_wifi_clear_ap_list();if(e==ESP_OK)cleanup_pending=0;else result_error=error(e);}
 }
 atomic_store_explicit(&state,3,memory_order_release);
}
static int scan_start(int index){(void)index;if(!config.dispatch)return -6;if(atomic_load_explicit(&state,memory_order_acquire)!=0)return -10048;atomic_store(&cancel_requested,0);atomic_store(&state,1);esp_err_t e=config.dispatch(scan_job,NULL);if(e!=ESP_OK){atomic_store(&state,0);return error(e);}return 0;}
static int scan_poll(int index){(void)index;int s=atomic_load_explicit(&state,memory_order_acquire);if(s==0)return -10038;return s==3?(result_error?result_error:1):0;}
static int scan_read(int index,HexWifiNetwork *out,int capacity){(void)index;if(atomic_load_explicit(&state,memory_order_acquire)!=3)return -10035;if(result_error)return result_error;int n=result_count<capacity?result_count:capacity;for(int i=0;i<n;i++)out[i]=results[i];atomic_store_explicit(&state,0,memory_order_release);return n;}
static int scan_cancel(int index){
 (void)index;int s=atomic_load_explicit(&state,memory_order_acquire);if(s==0)return 0;atomic_store_explicit(&cancel_requested,1,memory_order_release);
 if(s==2)(void)esp_wifi_scan_stop();
 int64_t start=esp_timer_get_time();while(atomic_load_explicit(&state,memory_order_acquire)!=3){if(esp_timer_get_time()-start>=(int64_t)config.cancel_timeout_ms*1000)return -10060;if(hex_thread_sleep_ms(1)<0)return -10050;}
 if(cleanup_pending){esp_err_t e=esp_wifi_clear_ap_list();if(e!=ESP_OK)return error(e);cleanup_pending=0;}
 atomic_store_explicit(&state,0,memory_order_release);return 0;
}
static int device_name(int index,const uint8_t *name,int n){(void)index;char value[33];copy(value,name,(size_t)n);value[n]=0;return error(esp_netif_set_hostname(config.station,value));}
int hex_esp32_wifi_init(const HexEspWifiConfig *value){
 if(installed)return -10048;if(!value || !value->station || value->interface_index<0 || value->interface_index>3 || !value->set_reconnection || !value->connect_timeout_ms || value->connect_timeout_ms>60000 || !value->cancel_timeout_ms || value->cancel_timeout_ms>60000)return -10022;
 uint8_t netif[44];int e=hex_netif_read(value->interface_index,netif);if(e<0)return e;if(netif[0]!=71 || netif[1] || netif[2] || netif[3])return -10022;
 wifi_mode_t mode;esp_err_t sdk=esp_wifi_get_mode(&mode);if(sdk!=ESP_OK)return error(sdk);if(mode!=WIFI_MODE_STA && mode!=WIFI_MODE_APSTA)return -6;
 HexWifiOps ops={count,interface_index,connect_station,disconnect_station,scan_start,scan_poll,scan_read,scan_cancel,device_name};e=hex_wifi_init(1,&ops);if(e<0)return e;HexWifiConnectOps stepwise={connect_begin,connect_poll};e=hex_wifi_connect_init(1,&stepwise);if(e<0)return e;config=*value;atomic_init(&state,0);atomic_init(&cancel_requested,0);installed=1;return 0;
}
