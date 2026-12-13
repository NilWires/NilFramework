/* A scripted MQTT 3.1.1 broker behind the socket service. No network I/O.
 * It takes at most 5 bytes a send and gives at most 3 bytes a receive, so that the client
 * meets partial writes and packets that arrive in pieces. One connection at a time. */
#include "nilframework_sockets.h"
#include "nilframework_socket_poll.h"
#include "nilframework_runtime.h"
#include <stdalign.h>
enum { CONNECTS, SUBSCRIBES, PUBLISHES, PUBACKS, PUBRECS, PUBCOMPS, PINGS, DISCONNECTS, PUBRELS, ERRORS, DUPLICATES, UNSUBSCRIBES, CONNECT_FLAGS, KEEP_ALIVE, OPEN, COUNTERS };
enum { CONNACK_CODE, DROP_ACKS, SILENT_PING, SILENT_CONNECT, REFUSE_TCP, SETTINGS };
typedef struct {int used,connected,eof,rx_length,tx_length,tx_position;uint8_t rx[512],tx[1024];} Peer;
static Peer peers[2];
static int counters[COUNTERS],settings[SETTINGS];
static int64_t ticks;
int mqtt_model_count(int kind){if(kind==OPEN){int n=0;for(int i=0;i<2;i++)n+=peers[i].used;return n;}return counters[kind];}
void mqtt_model_set(int key,int value){settings[key]=value;}
void mqtt_model_reset(void){for(int i=0;i<COUNTERS;i++)counters[i]=0;for(int i=0;i<SETTINGS;i++)settings[i]=0;}
static Peer *live(void){for(int i=0;i<2;i++)if(peers[i].used && peers[i].connected)return &peers[i];return 0;}
static void reply(Peer *p,const uint8_t *data,int count){if(p->tx_length+count>(int)sizeof(p->tx)){counters[ERRORS]++;return;}for(int i=0;i<count;i++)p->tx[p->tx_length++]=data[i];}
/* The broker publishes "hello" on model/in to the client; a QoS 2 message can come twice. */
void mqtt_model_deliver(int qos,int twice){
 Peer *p=live();if(!p){counters[ERRORS]++;return;}
 uint8_t packet[32]={(uint8_t)(0x30|qos<<1),0,0,8,'m','o','d','e','l','/','i','n'};int at=12;
 if(qos){packet[at++]=0;packet[at++]=77;}
 for(const char *s="hello";*s;s++)packet[at++]=(uint8_t)*s;
 packet[1]=(uint8_t)(at-2);reply(p,packet,at);
 if(twice){packet[0]|=8;reply(p,packet,at);}
}
void mqtt_model_close(void){Peer *p=live();if(p)p->eof=1;else counters[ERRORS]++;}
int64_t hex_clock_ticks(void){return ticks+=50000;}
int32_t hex_thread_sleep_ms(int32_t ms){if(ms<0)return -1;ticks+=(int64_t)ms*10000;return 0;}
int32_t hex_gpio_irq_poll_timed(int32_t *pin,int32_t *edge,int32_t *generation,int64_t *time){(void)pin;(void)edge;(void)generation;(void)time;return 0;}
int32_t hex_gpio_irq_dropped(void){return 0;}
int32_t hex_gpio_count(void){return 48;}
int32_t hex_gpio_close(int32_t pin){(void)pin;return -1;}
static int same(const uint8_t *data,const char *text,int length){for(int i=0;i<length;i++)if(data[i]!=(uint8_t)text[i])return 0;return text[length]==0;}
static void acknowledge(Peer *p,int type,const uint8_t *id){uint8_t packet[4]={(uint8_t)type,2,id[0],id[1]};reply(p,packet,4);}
static void handle(Peer *p,const uint8_t *packet,int body,int length){
 int type=packet[0]>>4,flags=packet[0]&15;const uint8_t *b=packet+body;
 switch(type){
  case 1:
   if(length<12 || !same(b+2,"MQTT",4) || b[0]!=0 || b[1]!=4 || b[6]!=4 || flags){counters[ERRORS]++;return;}
   counters[CONNECTS]++;counters[CONNECT_FLAGS]=b[7];counters[KEEP_ALIVE]=b[8]<<8|b[9];
   if(b[10]!=0 || b[11]!=12 || !same(b+12,"model-client",12))counters[ERRORS]++;
   if(b[7]&0x80){const uint8_t *user=b+24;if(user[0]!=0 || user[1]!=4 || !same(user+2,"user",4) || user[6]!=0 || user[7]!=6 || !same(user+8,"secret",6) || length!=38)counters[ERRORS]++;}
   else if(length!=24)counters[ERRORS]++;
   if(!settings[SILENT_CONNECT]){uint8_t ack[4]={0x20,2,0,(uint8_t)settings[CONNACK_CODE]};reply(p,ack,4);}
   break;
  case 3:{
   int qos=(flags>>1)&3;counters[PUBLISHES]++;if(flags&8)counters[DUPLICATES]++;
   if(b[0]!=0 || b[1]!=9 || !same(b+2,"model/out",9) || length!=11+(qos?2:0)+7 || !same(b+11+(qos?2:0),"payload",7)){counters[ERRORS]++;return;}
   if(qos && settings[DROP_ACKS]>0){settings[DROP_ACKS]--;return;}
   if(qos==1)acknowledge(p,0x40,b+11);else if(qos==2)acknowledge(p,0x50,b+11);
   break;}
  case 4:counters[PUBACKS]++;if(b[1]!=77)counters[ERRORS]++;break;
  case 5:counters[PUBRECS]++;if(b[1]!=77)counters[ERRORS]++;acknowledge(p,0x62,b);break;
  case 6:counters[PUBRELS]++;if(flags!=2)counters[ERRORS]++;acknowledge(p,0x70,b);break;
  case 7:counters[PUBCOMPS]++;break;
  case 8:{
   /* One granted level for each filter: the requested one, or a refusal for "denied". */
   uint8_t ack[12]={0x90,0,b[0],b[1]};int at=4,position=2;counters[SUBSCRIBES]++;if(flags!=2)counters[ERRORS]++;
   while(position<length && at<12){int n=b[position]<<8|b[position+1];ack[at++]=same(b+position+2,"denied",n)?0x80:b[position+2+n];position+=3+n;}
   ack[1]=(uint8_t)(at-2);reply(p,ack,at);break;}
  case 10:counters[UNSUBSCRIBES]++;if(flags!=2)counters[ERRORS]++;acknowledge(p,0xB0,b);break;
  case 12:counters[PINGS]++;if(!settings[SILENT_PING]){uint8_t pong[2]={0xD0,0};reply(p,pong,2);}break;
  case 14:counters[DISCONNECTS]++;break;
  default:counters[ERRORS]++;
 }
}
static int open_socket(int family,int type,int protocol,uintptr_t *result){(void)protocol;if(family!=2 || type!=1)counters[ERRORS]++;for(int i=0;i<2;i++)if(!peers[i].used){peers[i]=(Peer){.used=1};*result=(uintptr_t)&peers[i];return 0;}return -10024;}
static int close_socket(uintptr_t h){((Peer*)h)->used=0;return 0;}
static int bind_socket(uintptr_t h,const uint8_t *a,int f,uint32_t s,int port){(void)h;(void)a;(void)f;(void)s;(void)port;counters[ERRORS]++;return -10045;}
static int connect_socket(uintptr_t h,const uint8_t *address,int family,uint32_t scope,int port){(void)scope;Peer *p=(Peer*)h;if(family!=2 || port!=1883 || address[0]!=192 || address[3]!=7)counters[ERRORS]++;if(settings[REFUSE_TCP])return -10061;p->connected=1;return 0;}
static int send_socket(uintptr_t h,const uint8_t *data,int count,int flags,int timeout){
 Peer *p=(Peer*)h;(void)timeout;if(flags)return -10045;if(!p->connected)return -10057;if(p->eof)return -10054;
 int n=count>5?5:count;if(p->rx_length+n>(int)sizeof(p->rx)){counters[ERRORS]++;return -10055;}
 for(int i=0;i<n;i++)p->rx[p->rx_length++]=data[i];
 for(;;){
  if(p->rx_length<2)break;
  int length=0,shift=0,at=1;
  while(at<p->rx_length && at<5){length|=(p->rx[at]&127)<<shift;shift+=7;if(!(p->rx[at++]&128)){shift=-1;break;}}
  if(shift!=-1 || p->rx_length<at+length)break;
  handle(p,p->rx,at,length);
  int total=at+length;for(int i=total;i<p->rx_length;i++)p->rx[i-total]=p->rx[i];p->rx_length-=total;
 }
 return n;
}
static int receive_socket(uintptr_t h,uint8_t *data,int count,int flags,int timeout){
 Peer *p=(Peer*)h;(void)timeout;if(flags)return -10045;
 int left=p->tx_length-p->tx_position;if(!left){if(p->eof)return 0;counters[ERRORS]++;return -10060;}
 int n=count<left?count:left;if(n>3)n=3;for(int i=0;i<n;i++)data[i]=p->tx[p->tx_position++];
 if(p->tx_position==p->tx_length)p->tx_position=p->tx_length=0;
 return n;
}
static int send_to(uintptr_t h,const uint8_t *d,int c,int f,const uint8_t *a,int fam,uint32_t s,int port,int t){(void)h;(void)d;(void)c;(void)f;(void)a;(void)fam;(void)s;(void)port;(void)t;counters[ERRORS]++;return -10045;}
static int receive_from(uintptr_t h,uint8_t *d,int c,int f,uint8_t *a,int *fam,uint32_t *s,int *port,int t){(void)h;(void)d;(void)c;(void)f;(void)a;(void)fam;(void)s;(void)port;(void)t;counters[ERRORS]++;return -10045;}
static int endpoint_socket(uintptr_t h,int remote,uint8_t *a,int *fam,uint32_t *s,int *port){(void)h;(void)remote;(void)a;(void)fam;(void)s;(void)port;counters[ERRORS]++;return -10045;}
static int available_socket(uintptr_t h){Peer *p=(Peer*)h;return p->tx_length-p->tx_position;}
static int shutdown_socket(uintptr_t h,int how){(void)h;(void)how;return 0;}
static const HexSocketOps ops={open_socket,close_socket,bind_socket,connect_socket,send_socket,receive_socket,send_to,receive_from,endpoint_socket,available_socket,shutdown_socket};
static int poll_socket(uintptr_t raw,int microseconds,int mode){Peer *p=(Peer*)raw;(void)microseconds;return mode==0?(p->tx_length>p->tx_position || p->eof):mode==1?p->connected:0;}
static const HexSocketPollOps poll_ops={poll_socket};
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[131072];static int initialized;
void abort(void){__builtin_trap();}
int run_mqtt(void){
 if(!initialized){if(hex_sockets_init(1,&ops)<0 || hex_socket_poll_init(1,&poll_ops)<0)return 1;initialized=1;}
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=1;
 int n=ha_entry(&context);if(n!=255 || context.pending_exception)return 1000+n;
 if(mqtt_model_count(OPEN))return 3;if(counters[ERRORS])return 4;
 if(context.roots || context.value_roots || context.handles || context.eh_frames)return 5;
 return ha_collect(&context)!=HA_OK?6:0;
}
