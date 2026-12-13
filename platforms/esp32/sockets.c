#define _POSIX_C_SOURCE 200809L
#include "nilframework_socket_options.h"
#include "nilframework_socket_multicast.h"
#include "nilframework_sockets.h"
#include "nilframework_socket_server.h"
#include "nilframework_socket_poll.h"
#include "nilframework_socket_connect.h"
#include <sys/time.h>
#include "lwip/sockets.h"
#include <errno.h>
#include <string.h>
#include <limits.h>
/* BSP must initialize the TCP/IP stack before installing this provider.
   This never starts Wi-Fi, DHCP, DNS or a TLS connection. */
typedef union {struct sockaddr generic;
#if LWIP_IPV4
 struct sockaddr_in v4;
#endif
#if LWIP_IPV6
 struct sockaddr_in6 v6;
#endif
 struct sockaddr_storage storage;} Address;
static int failure(int timeout){
 int e=errno;if(e==EAGAIN || e==EWOULDBLOCK)return timeout>0?-10060:-10035;
 if(e==ETIMEDOUT)return -10060;if(e==ECONNREFUSED)return -10061;if(e==ECONNRESET)return -10054;if(e==ECONNABORTED)return -10053;
 if(e==ENETUNREACH)return -10051;if(e==ENETDOWN)return -10050;if(e==EHOSTUNREACH)return -10065;
 if(e==EBADF || e==ENOTSOCK)return -10038;if(e==EINVAL)return -10022;if(e==EADDRINUSE)return -10048;
 if(e==EAFNOSUPPORT)return -10047;if(e==EPROTONOSUPPORT)return -10043;if(e==ENOPROTOOPT)return -10042;
 if(e==ENOMEM || e==ENOBUFS)return -10055;if(e==EMFILE || e==ENFILE)return -10024;if(e==EACCES || e==EPERM)return -10013;
 if(e==ENOTCONN)return -10057;if(e==EISCONN)return -10056;if(e==EMSGSIZE)return -10040;if(e==EPIPE)return -10058;
 return -10014;
}
static int encode(Address *a,socklen_t *size,const uint8_t *bytes,int family,uint32_t scope,int port){
 memset(a,0,sizeof(*a));
#if LWIP_IPV4
 if(family==2){a->v4.sin_len=sizeof(a->v4);a->v4.sin_family=AF_INET;a->v4.sin_port=lwip_htons((uint16_t)port);memcpy(&a->v4.sin_addr,bytes,4);*size=sizeof(a->v4);return 0;}
#endif
#if LWIP_IPV6
 if(family==23){a->v6.sin6_len=sizeof(a->v6);a->v6.sin6_family=AF_INET6;a->v6.sin6_port=lwip_htons((uint16_t)port);a->v6.sin6_scope_id=scope;memcpy(&a->v6.sin6_addr,bytes,16);*size=sizeof(a->v6);return 0;}
#else
 (void)scope;
#endif
 return -10047;
}
static int decode(const Address *a,socklen_t size,uint8_t *bytes,int *family,uint32_t *scope,int *port){
 memset(bytes,0,16);
#if LWIP_IPV4
 if(a->generic.sa_family==AF_INET && size>=sizeof(a->v4)){*family=2;*scope=0;*port=lwip_ntohs(a->v4.sin_port);memcpy(bytes,&a->v4.sin_addr,4);return 0;}
#endif
#if LWIP_IPV6
 if(a->generic.sa_family==AF_INET6 && size>=sizeof(a->v6)){*family=23;*scope=a->v6.sin6_scope_id;*port=lwip_ntohs(a->v6.sin6_port);memcpy(bytes,&a->v6.sin6_addr,16);return 0;}
#endif
 return -10014;
}
static int timeout_option(int fd,int receive,int milliseconds){
 struct timeval value={.tv_sec=milliseconds/1000,.tv_usec=(milliseconds%1000)*1000};
 return lwip_setsockopt(fd,SOL_SOCKET,receive?SO_RCVTIMEO:SO_SNDTIMEO,&value,sizeof(value))<0?failure(0):0;
}
static int open_socket(int family,int type,int protocol,uintptr_t *result){
 int af;
#if LWIP_IPV4
 if(family==2)af=AF_INET;else
#endif
#if LWIP_IPV6
 if(family==23)af=AF_INET6;else
#endif
 return -10047;
 int fd=lwip_socket(af,type==1?SOCK_STREAM:SOCK_DGRAM,protocol);if(fd<0)return failure(0);*result=(uintptr_t)fd;return 0;
}
static int close_socket(uintptr_t raw){int e=lwip_close((int)raw);if(e==0 || errno==EBADF || errno==ENOTSOCK)return 0;return failure(0);}
static int bind_socket(uintptr_t raw,const uint8_t *bytes,int family,uint32_t scope,int port){Address a;socklen_t size;int e=encode(&a,&size,bytes,family,scope,port);if(e<0)return e;return lwip_bind((int)raw,&a.generic,size)<0?failure(0):0;}
/* While connecting, the stack reports a reset from the peer for a closed port and an abort
   for a peer that never answered. */
static int connect_failure(void){if(errno==ECONNRESET)return -10061;if(errno==ECONNABORTED)return -10060;return failure(0);}
static int connect_socket(uintptr_t raw,const uint8_t *bytes,int family,uint32_t scope,int port){Address a;socklen_t size;int e=encode(&a,&size,bytes,family,scope,port);if(e<0)return e;if(lwip_connect((int)raw,&a.generic,size)>=0)return 0;
 return connect_failure();}
#if LWIP_SOCKET_SELECT
/* A connect that does not wait: the caller polls for writable and then asks for the outcome. */
static void blocking(int fd,int on){int flags=lwip_fcntl(fd,F_GETFL,0);if(flags>=0)lwip_fcntl(fd,F_SETFL,on?flags&~O_NONBLOCK:flags|O_NONBLOCK);}
static int connect_begin(uintptr_t raw,const uint8_t *bytes,int family,uint32_t scope,int port){
 Address a;socklen_t size;int e=encode(&a,&size,bytes,family,scope,port);if(e<0)return e;
 int fd=(int)raw;blocking(fd,0);
 if(lwip_connect(fd,&a.generic,size)>=0){blocking(fd,1);return 0;}
 if(errno==EINPROGRESS)return 1;
 e=connect_failure();blocking(fd,1);return e;
}
static int connect_finish(uintptr_t raw){
 int fd=(int)raw,pending=0;socklen_t size=sizeof(pending);
 if(lwip_getsockopt(fd,SOL_SOCKET,SO_ERROR,&pending,&size)<0){int e=failure(0);blocking(fd,1);return e;}
 if(pending){blocking(fd,1);errno=pending;return connect_failure();}
 Address peer;socklen_t length=sizeof(peer);
 if(lwip_getpeername(fd,&peer.generic,&length)<0){if(errno==ENOTCONN)return 1;int e=failure(0);blocking(fd,1);return e;}
 blocking(fd,1);return 0;
}
#endif
static int send_socket(uintptr_t raw,const uint8_t *bytes,int count,int flags,int timeout){if(flags)return -10045;int e=timeout_option((int)raw,0,timeout);if(e<0)return e;ssize_t n=lwip_send((int)raw,bytes,(size_t)count,0);return n<0?failure(timeout):(int)n;}
static int receive_socket(uintptr_t raw,uint8_t *bytes,int count,int flags,int timeout){if(flags!=0 && flags!=2)return -10045;int e=timeout_option((int)raw,1,timeout);if(e<0)return e;ssize_t n=lwip_recv((int)raw,bytes,(size_t)count,flags==2?MSG_PEEK:0);return n<0?failure(timeout):(int)n;}
static int send_to(uintptr_t raw,const uint8_t *bytes,int count,int flags,const uint8_t *address,int family,uint32_t scope,int port,int timeout){
 if(flags)return -10045;Address a;socklen_t size;int e=encode(&a,&size,address,family,scope,port);if(e<0)return e;e=timeout_option((int)raw,0,timeout);if(e<0)return e;
 ssize_t n=lwip_sendto((int)raw,bytes,(size_t)count,0,&a.generic,size);return n<0?failure(timeout):(int)n;
}
static int receive_from(uintptr_t raw,uint8_t *bytes,int count,int flags,uint8_t *address,int *family,uint32_t *scope,int *port,int timeout){
 if(flags!=0 && flags!=2)return -10045;int e=timeout_option((int)raw,1,timeout);if(e<0)return e;Address a={0};socklen_t size=sizeof(a);
 ssize_t n=lwip_recvfrom((int)raw,bytes,(size_t)count,flags==2?MSG_PEEK:0,&a.generic,&size);if(n<0)return failure(timeout);e=decode(&a,size,address,family,scope,port);return e<0?e:(int)n;
}
static int endpoint_socket(uintptr_t raw,int remote,uint8_t *address,int *family,uint32_t *scope,int *port){Address a={0};socklen_t size=sizeof(a);int e=remote?lwip_getpeername((int)raw,&a.generic,&size):lwip_getsockname((int)raw,&a.generic,&size);if(e<0)return failure(0);return decode(&a,size,address,family,scope,port);}
static int available_socket(uintptr_t raw){int available=0;if(lwip_ioctl((int)raw,FIONREAD,&available)<0)return failure(0);return available<0?-10014:available;}
static int shutdown_socket(uintptr_t raw,int how){return lwip_shutdown((int)raw,how)<0?failure(0):0;}
static int listen_socket(uintptr_t raw,int backlog){return lwip_listen((int)raw,backlog)<0?failure(0):0;}
static int accept_socket(uintptr_t raw,int timeout,uintptr_t *result){int e=timeout_option((int)raw,1,timeout);if(e<0)return e;int fd=lwip_accept((int)raw,NULL,NULL);if(fd<0)return failure(timeout);*result=(uintptr_t)fd;return 0;}
static int multicast_socket(uintptr_t raw,int join,const uint8_t *group,int family,uint32_t interface_index){
#if LWIP_IPV4 && LWIP_IGMP
 if(family==2){struct ip_mreq request={0};memcpy(&request.imr_multiaddr,group,4);return lwip_setsockopt((int)raw,IPPROTO_IP,join?IP_ADD_MEMBERSHIP:IP_DROP_MEMBERSHIP,&request,sizeof(request))<0?failure(0):0;}
#endif
#if LWIP_IPV6 && LWIP_IPV6_MLD
 if(family==23){struct ipv6_mreq request={0};memcpy(&request.ipv6mr_multiaddr,group,16);request.ipv6mr_interface=interface_index;return lwip_setsockopt((int)raw,IPPROTO_IPV6,join?IPV6_JOIN_GROUP:IPV6_LEAVE_GROUP,&request,sizeof(request))<0?failure(0):0;}
#endif
 (void)raw;(void)join;(void)group;(void)family;(void)interface_index;return -6;
}
#if LWIP_SOCKET_SELECT
static int poll_socket(uintptr_t raw,int microseconds,int mode){
 if(raw>INT32_MAX || microseconds< -1 || mode<0 || mode>2)return -10022;
 int fd=(int)raw;fd_set selected;FD_ZERO(&selected);FD_SET(fd,&selected);
 if(!FD_ISSET(fd,&selected))return -10022;
 struct timeval timeout={0};timeout.tv_sec=microseconds<0?0:microseconds/1000000;timeout.tv_usec=microseconds<0?0:microseconds%1000000;
 int n=lwip_select(fd+1,mode==0?&selected:NULL,mode==1?&selected:NULL,mode==2?&selected:NULL,microseconds<0?NULL:&timeout);
 if(n<0)return failure(0);
 return n && FD_ISSET(fd,&selected)?1:0;
}
#endif
static int set_boolean_option(uintptr_t raw,int level,int name,int value){
 int native_level,native_name;
 if(level==65535){native_level=SOL_SOCKET;
  if(name==4)native_name=SO_REUSEADDR;
  else if(name==8)native_name=SO_KEEPALIVE;
  else return -10042;
 }else if(level==6 && name==1){native_level=IPPROTO_TCP;native_name=TCP_NODELAY;}
 else return -10042;
 int result=lwip_setsockopt((int)raw,native_level,native_name,&value,sizeof(value));
 return result<0?failure(0):result==0?0:-10014;
}
int hex_esp32_sockets_init(void){
 const HexSocketOps ops={open_socket,close_socket,bind_socket,connect_socket,send_socket,receive_socket,send_to,receive_from,endpoint_socket,available_socket,shutdown_socket};int e=hex_sockets_init(1,&ops);if(e<0)return e;
 const HexSocketOptionOps options={set_boolean_option};e=hex_socket_options_init(1,&options);if(e<0)return e;
 const HexSocketServerOps extension={listen_socket,accept_socket};e=hex_socket_server_init(1,&extension);if(e<0)return e;const HexSocketMulticastOps membership={multicast_socket};e=hex_socket_multicast_init(1,&membership);if(e<0)return e;
#if LWIP_SOCKET_SELECT
 const HexSocketPollOps polling={poll_socket};e=hex_socket_poll_init(1,&polling);if(e<0)return e;
 const HexSocketConnectOps connecting={connect_begin,connect_finish};return hex_socket_connect_init(1,&connecting);
#else
 return 0;
#endif
}
