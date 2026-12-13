#include "nilframework_sockets.h"
#include "nilframework_socket_tls.h"
#include "nilframework_tls.h"
#include "nilframework_system.h"
#include "nilframework_entropy.h"
#include "fixtures.h"
/* Include the real opt-in adapter so tests can verify its entire private pool
   is erased after disposal, without adding a shipped inspection API. */
#include "../../framework/native/tls_bearssl.c"
#ifdef TLS_MODEL_CUSTOM_INIT
int tls_model_install(void);
#define TLS_MODEL_INIT tls_model_install
#else
#define TLS_MODEL_INIT hex_tls_bearssl_init
#endif
static br_ssl_server_context peer;static br_skey_decoder_context peer_key;
static uint8_t peer_io[BR_SSL_BUFSIZE_BIDI],queued[65536];static br_x509_certificate chain;
static int opened,connected,queue_start,queue_end,requests,replies,wire_calls,errors,entropy_fail,clock_fail,tamper,close_notify;
static int peer_variant;static uint8_t corrupt_certificate[sizeof(fixture_leaf_der)];static uint32_t random_serial=1;static int64_t monotonic,utc;
#ifndef TLS_MODEL_REQUEST
#define TLS_MODEL_REQUEST "NilFramework encrypted model payload"
#endif
#ifndef TLS_MODEL_RESPONSE
#define TLS_MODEL_RESPONSE "real TLS peer response"
#endif
static const uint8_t request[]=TLS_MODEL_REQUEST,response[]=TLS_MODEL_RESPONSE;
#ifndef TLS_MODEL_ACCEPT_REQUEST
#define TLS_MODEL_ACCEPT_REQUEST(data,n) (((n)==sizeof(request)-1 && !memcmp((data),request,(n)))?1:-1)
#endif
size_t strlen(const char *p){size_t n=0;while(p[n])n++;return n;}
int strcmp(const char *a,const char *b){while(*a && *a==*b){a++;b++;}return (unsigned char)*a-(unsigned char)*b;}
int strncmp(const char *a,const char *b,size_t n){for(size_t i=0;i<n;i++){if(a[i]!=b[i])return (unsigned char)a[i]-(unsigned char)b[i];if(!a[i])break;}return 0;}
char *strchr(const char *p,int c){for(;;p++){if(*p==(char)c)return (char *)p;if(!*p)return 0;}}
#ifndef TLS_MODEL_SDK
void abort(void){__builtin_trap();}
#endif
int64_t hex_clock_ticks(void){return monotonic++;}
static void pump_peer(void){for(int iteration=0;iteration<1000;iteration++){unsigned state=br_ssl_engine_current_state(&peer.eng);size_t n;
 if(state&BR_SSL_SENDREC){unsigned char *data=br_ssl_engine_sendrec_buf(&peer.eng,&n);if(!data || !n || n>sizeof(queued)-(size_t)queue_end){errors++;return;}memcpy(queued+queue_end,data,n);if(tamper && data[0]==23){queued[queue_end+(int)n-1]^=1;tamper=0;}queue_end+=(int)n;br_ssl_engine_sendrec_ack(&peer.eng,n);continue;}
 if(state&BR_SSL_RECVAPP){unsigned char *data=br_ssl_engine_recvapp_buf(&peer.eng,&n);if(!data){errors++;return;}int accepted=TLS_MODEL_ACCEPT_REQUEST(data,n);if(accepted<0){errors++;return;}requests+=accepted;br_ssl_engine_recvapp_ack(&peer.eng,n);continue;}
 if(requests && !replies && state&BR_SSL_SENDAPP){unsigned char *data=br_ssl_engine_sendapp_buf(&peer.eng,&n);if(!data || n<sizeof(response)-1){errors++;return;}memcpy(data,response,sizeof(response)-1);br_ssl_engine_sendapp_ack(&peer.eng,sizeof(response)-1);br_ssl_engine_flush(&peer.eng,0);replies++;continue;}
 if(replies && close_notify && !(state&BR_SSL_CLOSED)){close_notify=0;br_ssl_engine_close(&peer.eng);continue;}return;
 }errors++;}
static int peer_open(int family,int type,int protocol,uintptr_t *out){if(opened || family!=2 || type!=1 || protocol!=6)return -10022;opened=1;*out=1;return 0;}
static int peer_close(uintptr_t h){if(h!=1 || !opened)return -10038;opened=connected=0;wipe(&peer,sizeof(peer));wipe(&peer_key,sizeof(peer_key));wipe(peer_io,sizeof(peer_io));wipe(queued,sizeof(queued));queue_start=queue_end=0;return 0;}
static int peer_connect(uintptr_t h,const uint8_t *a,int family,uint32_t scope,int port){(void)a;if(h!=1 || !opened || family!=2 || scope || port!=443)return -10022;connected=1;requests=replies=wire_calls=queue_start=queue_end=0;br_skey_decoder_init(&peer_key);br_skey_decoder_push(&peer_key,fixture_leaf_key_der,sizeof(fixture_leaf_key_der));if(br_skey_decoder_last_error(&peer_key) || br_skey_decoder_key_type(&peer_key)!=BR_KEYTYPE_RSA)return -10014;if(peer_variant==1){chain.data=(unsigned char *)fixture_leaf_client_only_der;chain.data_len=sizeof(fixture_leaf_client_only_der);}else if(peer_variant==2){memcpy(corrupt_certificate,fixture_leaf_der,sizeof(fixture_leaf_der));corrupt_certificate[sizeof(corrupt_certificate)-1]^=1;chain.data=corrupt_certificate;chain.data_len=sizeof(corrupt_certificate);}else if(peer_variant==3){chain.data=(unsigned char *)fixture_leaf_critical_der;chain.data_len=sizeof(fixture_leaf_critical_der);}else{chain.data=(unsigned char *)fixture_leaf_der;chain.data_len=sizeof(fixture_leaf_der);}br_ssl_server_init_mine2g(&peer,&chain,1,br_skey_decoder_get_rsa(&peer_key));br_ssl_engine_set_buffer(&peer.eng,peer_io,sizeof(peer_io),1);uint8_t seed[32];for(int i=0;i<32;i++)seed[i]=(uint8_t)(random_serial+i);br_ssl_engine_inject_entropy(&peer.eng,seed,sizeof(seed));wipe(seed,sizeof(seed));return br_ssl_server_reset(&peer)?0:-10014;}
static int peer_send(uintptr_t h,const uint8_t *data,int count,int flags,int timeout){if(h!=1 || !opened || !connected || flags || timeout<1)return -10022;wire_calls++;pump_peer();size_t capacity;unsigned char *to=br_ssl_engine_recvrec_buf(&peer.eng,&capacity);if(!to || !capacity)return -10014;size_t n=(size_t)count;if(n>capacity)n=capacity;if(n>73)n=73;memcpy(to,data,n);br_ssl_engine_recvrec_ack(&peer.eng,n);pump_peer();return errors?-10014:(int)n;}
static int peer_receive(uintptr_t h,uint8_t *data,int count,int flags,int timeout){if(h!=1 || !opened || !connected || flags || timeout<1)return -10022;wire_calls++;pump_peer();if(queue_start==queue_end){queue_start=queue_end=0;return br_ssl_engine_current_state(&peer.eng)&BR_SSL_CLOSED?0:-10060;}int n=queue_end-queue_start;if(n>count)n=count;if(n>97)n=97;memcpy(data,queued+queue_start,(size_t)n);queue_start+=n;return n;}
static int bind_unused(uintptr_t h,const uint8_t *p,int f,uint32_t s,int port){(void)h;(void)p;(void)f;(void)s;(void)port;return -6;}
static int send_to_unused(uintptr_t h,const uint8_t *p,int n,int flags,const uint8_t *a,int f,uint32_t s,int port,int t){(void)h;(void)p;(void)n;(void)flags;(void)a;(void)f;(void)s;(void)port;(void)t;return -6;}
static int receive_from_unused(uintptr_t h,uint8_t *p,int n,int flags,uint8_t *a,int *f,uint32_t *s,int *port,int t){(void)h;(void)p;(void)n;(void)flags;(void)a;(void)f;(void)s;(void)port;(void)t;return -6;}
static int endpoint_unused(uintptr_t h,int r,uint8_t *a,int *f,uint32_t *s,int *port){(void)h;(void)r;(void)a;(void)f;(void)s;(void)port;return -6;}
static int available_unused(uintptr_t h){if(h!=1 || !opened)return -10038;pump_peer();return queue_end-queue_start;}static int shutdown_unused(uintptr_t h,int how){(void)h;(void)how;return -6;}
static int owner(void *p){(void)p;return 1;}static int reset_reason(void *p){(void)p;return 0;}
static int read_clock(void *p,int64_t *out){(void)p;if(clock_fail)return -6;*out=utc;return 0;}static int write_clock(void *p,int64_t value){(void)p;utc=value;return 0;}
static int entropy(void *p,uint32_t out[4]){(void)p;if(entropy_fail)return -8;/* Explicit deterministic entropy fixture, NEVER a production RNG. */for(int i=0;i<4;i++){random_serial=random_serial*1664525u+1013904223u;out[i]=random_serial;}return 0;}
static int prepare(int variant){peer_variant=variant;uint8_t address[4]={127,0,0,1};errors=tamper=entropy_fail=clock_fail=0;close_notify=1;utc=FIXTURE_UTC_TICKS;monotonic=0;int socket=hex_socket_open(2,1,6);if(socket<1 || hex_socket_connect(socket,address,2,0,443))return -1;return socket;}
static int authenticate(int socket,const char *host){return hex_tls_open(socket,0,3072,4,(const uint8_t *)host,(int)strlen(host),0,0,0,0,fixture_root_der,sizeof(fixture_root_der),30000);}
static int erased(void){const unsigned char *p=(const unsigned char *)&client;for(size_t i=0;i<sizeof(client);i++)if(p[i])return 0;return 1;}
static int initialize(void){static int initialized;if(!initialized){HexSocketOps socket_ops={peer_open,peer_close,bind_unused,peer_connect,peer_send,peer_receive,send_to_unused,receive_from_unused,endpoint_unused,available_unused,shutdown_unused};HexSystemOps system_ops={owner,read_clock,write_clock,0,0,0,reset_reason,0};HexSystemConfig system_config={1,&system_ops,0};HexEntropyConfig entropy_config={1,owner,entropy,0};if(hex_sockets_init(1,&socket_ops) || hex_system_init(&system_config) || hex_entropy_init(&entropy_config) || TLS_MODEL_INIT())return 1;initialized=1;}return 0;}
int run_real_tls(void){if(initialize())return 1;
 for(int entry=0;entry<3;entry++){int socket=prepare(0);int tls=authenticate(socket,"nilframework.test");if(socket<1 || tls<1)return 100-tls;if(hex_socket_close(socket)!=-10035)return 2;uint8_t data[sizeof(response)+2];memset(data,0x55,sizeof(data));if(hex_tls_write(tls,request,sizeof(request)-1,0,sizeof(request)-1,30000)!=(int)sizeof(request)-1 || hex_tls_read(tls,data,sizeof(data),1,sizeof(response)-1,30000)!=(int)sizeof(response)-1 || data[0]!=0x55 || data[sizeof(response)]!=0x55 || memcmp(data+1,response,sizeof(response)-1) || hex_tls_read(tls,data,sizeof(data),0,1,30000)!=0 || requests!=1 || replies!=1 || errors)return 3;if(hex_tls_close(tls) || !erased() || hex_socket_close(socket) || opened)return 4;}
 int socket=prepare(1);int tls=authenticate(socket,"nilframework.test");if(tls!=-20000-BR_ERR_X509_FORBIDDEN_KEY_USAGE || requests || !erased() || hex_socket_close(socket))return 12;socket=prepare(2);tls=authenticate(socket,"nilframework.test");if((tls!=-20000-BR_ERR_X509_BAD_SIGNATURE && tls!=-20000-BR_ERR_X509_NOT_TRUSTED) || requests || !erased() || hex_socket_close(socket))return 13;socket=prepare(3);tls=authenticate(socket,"nilframework.test");if(tls!=-20000-BR_ERR_X509_CRITICAL_EXTENSION || requests || !erased() || hex_socket_close(socket))return 14;socket=prepare(0);tls=authenticate(socket,"wrong.test");if(tls!=-20000-BR_ERR_X509_BAD_SERVER_NAME || requests || !erased() || hex_socket_close(socket))return 5;
 socket=prepare(0);utc=FIXTURE_EXPIRED_TICKS;tls=authenticate(socket,"nilframework.test");if(tls!=-20000-BR_ERR_X509_EXPIRED || requests || !erased() || hex_socket_close(socket))return 6;
 socket=prepare(0);entropy_fail=1;tls=authenticate(socket,"nilframework.test");if(tls!=-8 || wire_calls || !erased() || hex_socket_close(socket))return 7;
 socket=prepare(0);clock_fail=1;tls=authenticate(socket,"nilframework.test");if(tls!=-6 || wire_calls || !erased() || hex_socket_close(socket))return 8;
 socket=prepare(0);tls=authenticate(socket,"nilframework.test");if(tls<1)return 9;tamper=1;uint8_t data[64];memset(data,0x55,sizeof(data));if(hex_tls_write(tls,request,sizeof(request)-1,0,sizeof(request)-1,30000)!=(int)sizeof(request)-1 || hex_tls_read(tls,data,sizeof(data),0,sizeof(data),30000)!=-20000-BR_ERR_BAD_MAC || data[0]!=0x55 || hex_tls_read(tls,data,sizeof(data),0,1,30000)!=-4)return 10;if(hex_tls_close(tls) || !erased() || hex_socket_close(socket) || errors || opened)return 11;return 0;
}
