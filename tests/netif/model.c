#include "nilframework_netif.h"
#include "nilframework_runtime.h"
#include <stdalign.h>
#ifdef NETIF_SDK
#include "nilframework_esp32_netif.h"
#endif
static HexNetifInfo info;static int state,initialized;
void netif_model_change(int n){state=n;info=(HexNetifInfo){.type=6,.flags=7,.config_id=42,.mac={2,0,0,0,0,1},.address={192,0,2,10},.mask={255,255,255,0},.gateway={192,0,2,1},.dns={{192,0,2,53}},.dns_count=1};}
#ifndef NETIF_SDK
static int count(void){return state==3?0:2;}
static int read_info(int i,HexNetifInfo *p){*p=info;if(i==1 || state==1){p->flags=0;for(int j=0;j<4;j++)p->address[j]=0;}if(state==2)p->dns_count=3;return 0;}
static int configure(int i,int op,const uint8_t *b,int n){(void)i;if(op==1 || op==3){info.flags|=2;return 0;}if(op==2){info.flags&=~2u;return 0;}if(op==4 && n==12){for(int j=0;j<4;j++){info.address[j]=b[j];info.mask[j]=b[j+4];info.gateway[j]=b[j+8];}info.flags&=~2u;return 0;}if(op==5 && (n==4 || n==8)){info.dns_count=n/4;for(int j=0;j<n;j++)((uint8_t*)info.dns)[j]=b[j];return 0;}if(op==6 && n==6){for(int j=0;j<6;j++)info.mac[j]=b[j];return 0;}return -10022;}
#else
struct esp_netif_obj {int index;};static struct esp_netif_obj handles[2]={{0},{1}};
esp_err_t esp_netif_get_ip_info(esp_netif_t *n,esp_netif_ip_info_t *ip){(void)n;if(state==2)return ESP_ERR_INVALID_ARG;*ip=(esp_netif_ip_info_t){0};if(!state){for(int i=0;i<4;i++)((uint8_t*)&ip->ip.addr)[i]=info.address[i];}for(int i=0;i<4;i++){((uint8_t*)&ip->netmask.addr)[i]=info.mask[i];((uint8_t*)&ip->gw.addr)[i]=info.gateway[i];}return ESP_OK;}
esp_err_t esp_netif_get_mac(esp_netif_t *n,uint8_t mac[]){(void)n;for(int i=0;i<6;i++)mac[i]=info.mac[i];return ESP_OK;}
esp_err_t esp_netif_set_mac(esp_netif_t *n,uint8_t mac[]){(void)n;for(int i=0;i<6;i++)info.mac[i]=mac[i];return ESP_OK;}
bool esp_netif_is_netif_up(esp_netif_t *n){return !state && n->index==0;}
esp_err_t esp_netif_dhcpc_get_status(esp_netif_t *n,esp_netif_dhcp_status_t *s){(void)n;*s=(info.flags&2)?ESP_NETIF_DHCP_STARTED:ESP_NETIF_DHCP_STOPPED;return ESP_OK;}
esp_err_t esp_netif_dhcpc_start(esp_netif_t *n){(void)n;if(info.flags&2)return ESP_ERR_ESP_NETIF_DHCP_ALREADY_STARTED;info.flags|=2;return ESP_OK;}
esp_err_t esp_netif_dhcpc_stop(esp_netif_t *n){(void)n;if(!(info.flags&2))return ESP_ERR_ESP_NETIF_DHCP_ALREADY_STOPPED;info.flags&=~2u;return ESP_OK;}
esp_err_t esp_netif_get_dns_info(esp_netif_t *n,esp_netif_dns_type_t type,esp_netif_dns_info_t *dns){(void)n;if((int)type>=info.dns_count)return ESP_ERR_ESP_NETIF_DNS_NOT_CONFIGURED;*dns=(esp_netif_dns_info_t){0};dns->ip.type=ESP_IPADDR_TYPE_V4;for(int i=0;i<4;i++)((uint8_t*)&dns->ip.u_addr.ip4.addr)[i]=info.dns[type][i];return ESP_OK;}
#endif
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[65536];
void abort(void){__builtin_trap();}
int run_netif(void){
#ifndef NETIF_UNAVAILABLE
 #ifdef NETIF_SDK
 if(!initialized){HexEspNetif entries[2]={{&handles[0],6,42,1},{&handles[1],71,43,0}};if(hex_esp32_netif_init(entries,2)!=0 || hex_esp32_netif_init(entries,2)!=-10048)return 1;initialized=1;}
#else
 if(!initialized){HexNetifOps ops={count,read_info,configure};if(hex_netif_init(1,&ops)!=0 || hex_netif_init(1,&ops)!=-10048)return 1;initialized=1;}
#endif
#else
 (void)initialized;(void)count;(void)read_info;(void)configure;
#endif
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=1;for(int i=0;i<3;i++){int n=ha_entry(&context);if(n!=255 || context.pending_exception)return 1000+n;if(context.roots || context.handles || context.eh_frames)return 3;if(ha_collect(&context)!=HA_OK)return 4;}return 0;
}

static int64_t ticks;
int64_t hex_clock_ticks(void){return ticks;}
int32_t hex_thread_sleep_ms(int32_t ms){if(ms<0)return -1;ticks+=(int64_t)ms*10000;return 0;}
int32_t hex_gpio_irq_poll_timed(int32_t *pin,int32_t *edge,int32_t *generation,int64_t *timestamp){(void)pin;(void)edge;(void)generation;(void)timestamp;return 0;}
int32_t hex_gpio_irq_dropped(void){return 0;}
int32_t hex_gpio_count(void){return 48;}
int32_t hex_gpio_close(int32_t pin){(void)pin;return -1;}
