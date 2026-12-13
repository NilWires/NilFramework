#include "nilframework_wifi.h"
#include <limits.h>
static HexWifiOps ops;static HexWifiConnectOps connecting;static int ready,serial;
typedef struct {int token,quarantine,completed;} Scan;static Scan scans[4];
int hex_wifi_init(uint32_t version,const HexWifiOps *value){if(ready)return -10048;if(version!=1 || !value || !value->count || !value->interface_index || !value->connect || !value->disconnect || !value->scan_start || !value->scan_poll || !value->scan_read || !value->scan_cancel)return -10022;ops=*value;ready=1;return 0;}
int32_t hex_wifi_count(void){if(!ready)return -6;int n=ops.count();return n>4?-10014:n;}
static int adapter(int index){int n=hex_wifi_count();if(n<0)return n;return index>=0 && index<n?0:-10049;}
static int text(const uint8_t *p,int n,int max,int empty){if(n<(!empty) || n>max || (n && !p))return 0;for(int i=0;i<n;i++)if(!p[i])return 0;return 1;}
int32_t hex_wifi_interface(int32_t index){int e=adapter(index);if(e<0)return e;int n=ops.interface_index(index);return n>3?-10014:n;}
int32_t hex_wifi_connect(int32_t index,const uint8_t *ssid,int32_t sn,const uint8_t *password,int32_t pn,int32_t reconnection){int e=adapter(index);if(e<0)return e;if(scans[index].token)return -10048;if(!text(ssid,sn,32,0) || !text(password,pn,64,1) || reconnection<0 || reconnection>1)return -10022;int n=ops.connect(index,ssid,sn,password,pn,reconnection);return n>6?-10014:n;}
int hex_wifi_connect_init(uint32_t version,const HexWifiConnectOps *value){if(!ready)return -6;if(connecting.begin)return -10048;if(version!=1 || !value || !value->begin || !value->poll)return -10022;connecting=*value;return 0;}
int32_t hex_wifi_connect_begin(int32_t index,const uint8_t *ssid,int32_t sn,const uint8_t *password,int32_t pn,int32_t reconnection){int e=adapter(index);if(e<0)return e;if(!connecting.begin)return -6;if(scans[index].token)return -10048;if(!text(ssid,sn,32,0) || !text(password,pn,64,1) || reconnection<0 || reconnection>1)return -10022;int n=connecting.begin(index,ssid,sn,password,pn,reconnection);return n>0?-10014:n;}
int32_t hex_wifi_connect_poll(int32_t index){int e=adapter(index);if(e<0)return e;if(!connecting.poll)return -6;int n=connecting.poll(index);return n>7?-10014:n;}
int32_t hex_wifi_disconnect(int32_t index){int e=adapter(index);if(e<0)return e;if(scans[index].token)return -10048;return ops.disconnect(index);}
int32_t hex_wifi_name(int32_t index,const uint8_t *name,int32_t length){int e=adapter(index);if(e<0)return e;if(!text(name,length,32,0))return -10022;return ops.device_name?ops.device_name(index,name,length):-6;}
static int locate(int ticket){for(int i=0;i<4;i++)if(ticket>0 && scans[i].token==ticket)return i;return -1;}
int32_t hex_wifi_scan_cancel(int32_t ticket){int i=locate(ticket);if(i<0)return ticket>0 && ticket<=serial?0:-10038;int e=ops.scan_cancel(i);if(e<0){scans[i].quarantine=1;return e;}scans[i]=(Scan){0};return 0;}
int32_t hex_wifi_scan_start(int32_t index){int e=adapter(index);if(e<0)return e;if(scans[index].quarantine){e=hex_wifi_scan_cancel(scans[index].token);if(e<0)return e;}if(scans[index].token)return -10048;if(serial==INT_MAX)return -10024;e=ops.scan_start(index);if(e<0)return e;scans[index]=(Scan){.token=++serial};return serial;}
int32_t hex_wifi_scan_poll(int32_t ticket){int i=locate(ticket);if(i<0 || scans[i].quarantine)return -10038;int e=ops.scan_poll(i);if(e==1)scans[i].completed=1;return e>1?-10014:e;}
int32_t hex_wifi_scan_read(int32_t ticket,uint8_t *out,int32_t capacity){int i=locate(ticket);if(i<0 || scans[i].quarantine)return -10038;if(!scans[i].completed)return -10035;if(!out || capacity<1 || capacity>16)return -10022;HexWifiNetwork records[16]={0};int n=ops.scan_read(i,records,capacity);if(n<0)return n;if(n>capacity)return -10014;for(int j=0;j<n;j++)if(records[j].ssid_length>32)return -10014;
 for(int j=0;j<n;j++){uint8_t *p=out+j*40;for(int k=0;k<40;k++)p[k]=0;for(int k=0;k<6;k++)p[k]=records[j].bssid[k];p[6]=records[j].ssid_length;p[7]=(uint8_t)records[j].rssi;for(int k=0;k<records[j].ssid_length;k++)p[8+k]=records[j].ssid[k];}
 /* Reading copied results consumes provider scan state only on success. */
 scans[i]=(Scan){0};return n;
}
