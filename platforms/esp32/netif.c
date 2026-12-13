#include "nilframework_esp32_netif.h"
static HexEspNetif entries[4];static int length,installed;
static int error(esp_err_t e){if(e==ESP_OK)return 0;if(e==ESP_ERR_NO_MEM)return -10055;if(e==ESP_ERR_NOT_SUPPORTED)return -6;if(e==ESP_ERR_INVALID_ARG)return -10022;return -10050;}
static int count(void){return length;}
static void copy(uint8_t *to,const void *from,int n){const uint8_t *p=from;for(int i=0;i<n;i++)to[i]=p[i];}
static int read_info(int index,HexNetifInfo *out){
 HexEspNetif *entry=&entries[index];esp_netif_ip_info_t ip;esp_netif_dhcp_status_t dhcp;esp_err_t e;
 if((e=esp_netif_get_ip_info(entry->handle,&ip))!=ESP_OK)return error(e);
 if((e=esp_netif_get_mac(entry->handle,out->mac))!=ESP_OK)return error(e);
 if((e=esp_netif_dhcpc_get_status(entry->handle,&dhcp))!=ESP_OK)return error(e);
 out->type=entry->type;out->config_id=entry->config_id;out->flags=(esp_netif_is_netif_up(entry->handle)?HEX_NETIF_UP:0)|(dhcp==ESP_NETIF_DHCP_STARTED?HEX_NETIF_DHCP:0)|(entry->auto_dns?HEX_NETIF_AUTO_DNS:0);
 copy(out->address,&ip.ip.addr,4);copy(out->mask,&ip.netmask.addr,4);copy(out->gateway,&ip.gw.addr,4);out->dns_count=0;
 for(int i=0;i<2;i++){esp_netif_dns_info_t dns;e=esp_netif_get_dns_info(entry->handle,(esp_netif_dns_type_t)i,&dns);if(e==ESP_ERR_ESP_NETIF_DNS_NOT_CONFIGURED)continue;if(e!=ESP_OK)return error(e);if(dns.ip.type==ESP_IPADDR_TYPE_V4 && dns.ip.u_addr.ip4.addr!=0)copy(out->dns[out->dns_count++],&dns.ip.u_addr.ip4.addr,4);}
 return 0;
}
static int configure(int index,int op,const uint8_t *data,int n){
 esp_netif_t *netif=entries[index].handle;esp_err_t e;
 if(op==6 && n==6){uint8_t mac[6];copy(mac,data,6);return error(esp_netif_set_mac(netif,mac));}
 if(op==2 || op==3){e=esp_netif_dhcpc_stop(netif);if(e!=ESP_OK && e!=ESP_ERR_ESP_NETIF_DHCP_ALREADY_STOPPED)return error(e);if(op==2)return 0;}
 if(op==1 || op==3){e=esp_netif_dhcpc_start(netif);return e==ESP_ERR_ESP_NETIF_DHCP_ALREADY_STARTED?0:error(e);}
 /* Static reconfiguration needs a BSP-owned transactional policy. */
 return -6;
}
int hex_esp32_netif_init(const HexEspNetif *interfaces,int n){
 if(installed)return -10048;if(n<0 || n>4 || (n && !interfaces))return -10022;
 for(int i=0;i<n;i++){if(!interfaces[i].handle || (interfaces[i].type!=1 && interfaces[i].type!=6 && interfaces[i].type!=71 && interfaces[i].type!=72) || (interfaces[i].auto_dns!=0 && interfaces[i].auto_dns!=1))return -10022;for(int j=0;j<i;j++)if(interfaces[j].handle==interfaces[i].handle)return -10022;}
 HexNetifOps ops={count,read_info,configure};int e=hex_netif_init(1,&ops);if(e<0)return e;
 for(int i=0;i<n;i++)entries[i]=interfaces[i];length=n;installed=1;return 0;
}
