#define _POSIX_C_SOURCE 200809L
#include <sys/time.h>
#include "lwip/sockets.h"
#include <errno.h>
#define SOCKET_MODEL_LWIP 1
#include "model.c"
/* Real SDK declarations, deterministic peer implementation; no OS sockets. */
static int saved_errno,send_timeouts[8],receive_timeouts[8];
int *__errno(void){return &saved_errno;}
size_t strlen(const char *text){size_t n=0;while(text[n])n++;return n;}
int strncmp(const char *left,const char *right,size_t n){for(size_t i=0;i<n;i++){unsigned char a=(unsigned char)left[i],b=(unsigned char)right[i];if(a!=b)return (int)a-(int)b;if(a==0)return 0;}return 0;}
typedef union {struct sockaddr generic;struct sockaddr_in v4;struct sockaddr_in6 v6;struct sockaddr_storage storage;} SdkAddress;
static int sdk_result(int n){if(n>=0)return n;switch(n){case -10050:errno=ENETDOWN;break;case -10048:errno=EADDRINUSE;break;case -10049:errno=EADDRNOTAVAIL;break;case -10061:errno=ECONNREFUSED;break;case -10060:errno=EWOULDBLOCK;break;case -10055:errno=ENOMEM;break;case -10038:errno=EBADF;break;case -10057:errno=ENOTCONN;break;case -10045:errno=EOPNOTSUPP;break;default:errno=EFAULT;break;}return -1;}
static Peer *peer(int fd){return fd>=20 && fd<28 && peers[fd-20].used?&peers[fd-20]:NULL;}
static int unpack(const struct sockaddr *input,socklen_t size,uint8_t *bytes,int *family,uint32_t *scope,int *port){const SdkAddress *a=(const SdkAddress*)input;
 if(input->sa_family==AF_INET && size==sizeof(a->v4)){*family=2;*scope=0;*port=lwip_ntohs(a->v4.sin_port);copy(bytes,(const uint8_t*)&a->v4.sin_addr,4);return 0;}
 if(input->sa_family==AF_INET6 && size==sizeof(a->v6)){*family=23;*scope=a->v6.sin6_scope_id;*port=lwip_ntohs(a->v6.sin6_port);copy(bytes,(const uint8_t*)&a->v6.sin6_addr,16);return 0;}
 errors++;errno=EINVAL;return -1;
}
static int pack(struct sockaddr *output,socklen_t *size,const uint8_t *bytes,int family,uint32_t scope,int port){SdkAddress address={0};socklen_t needed;
 if(family==2){address.v4.sin_len=sizeof(address.v4);address.v4.sin_family=AF_INET;address.v4.sin_port=lwip_htons((uint16_t)port);copy((uint8_t*)&address.v4.sin_addr,bytes,4);needed=sizeof(address.v4);}
 else{address.v6.sin6_len=sizeof(address.v6);address.v6.sin6_family=AF_INET6;address.v6.sin6_port=lwip_htons((uint16_t)port);address.v6.sin6_scope_id=scope;copy((uint8_t*)&address.v6.sin6_addr,bytes,16);needed=sizeof(address.v6);}
 if(*size<needed){errors++;errno=EINVAL;return -1;}copy((uint8_t*)output,(const uint8_t*)&address,(int)needed);*size=needed;return 0;
}
int lwip_socket(int family,int type,int protocol){uintptr_t h=0;int e=open_socket(family==AF_INET?2:23,type==SOCK_STREAM?1:2,protocol,&h);if(e<0)return sdk_result(e);int index=(int)((Peer*)h-peers);send_timeouts[index]=receive_timeouts[index]=0;return 20+index;}
int lwip_close(int descriptor){Peer *p=peer(descriptor);if(!p){errno=EBADF;return -1;}return sdk_result(close_socket((uintptr_t)p));}
int lwip_bind(int descriptor,const struct sockaddr *a,socklen_t size){uint8_t bytes[16]={0};int family,port;uint32_t scope;if(unpack(a,size,bytes,&family,&scope,&port)<0)return -1;return sdk_result(bind_socket((uintptr_t)peer(descriptor),bytes,family,scope,port));}
int lwip_connect(int descriptor,const struct sockaddr *a,socklen_t size){uint8_t bytes[16]={0};int family,port;uint32_t scope;if(unpack(a,size,bytes,&family,&scope,&port)<0)return -1;return sdk_result(connect_socket((uintptr_t)peer(descriptor),bytes,family,scope,port));}
int lwip_setsockopt(int descriptor,int level,int option,const void *value,socklen_t size){
 if(peer(descriptor) && size==sizeof(int)){
  if(level==SOL_SOCKET && option==SO_REUSEADDR)return sdk_result(set_boolean((uintptr_t)peer(descriptor),65535,4,*(const int*)value));
  if(level==SOL_SOCKET && option==SO_KEEPALIVE)return sdk_result(set_boolean((uintptr_t)peer(descriptor),65535,8,*(const int*)value));
  if(level==IPPROTO_TCP && option==TCP_NODELAY)return sdk_result(set_boolean((uintptr_t)peer(descriptor),6,1,*(const int*)value));
 }


#if LWIP_IGMP
 if(peer(descriptor) && level==IPPROTO_IP && (option==IP_ADD_MEMBERSHIP || option==IP_DROP_MEMBERSHIP) && size==sizeof(struct ip_mreq)){const struct ip_mreq *r=value;if(r->imr_interface.s_addr!=0)errors++;return sdk_result(multicast_socket((uintptr_t)peer(descriptor),option==IP_ADD_MEMBERSHIP,(const uint8_t*)&r->imr_multiaddr,2,0));}

#endif
#if LWIP_IPV6_MLD
 if(peer(descriptor) && level==IPPROTO_IPV6 && (option==IPV6_JOIN_GROUP || option==IPV6_LEAVE_GROUP) && size==sizeof(struct ipv6_mreq)){const struct ipv6_mreq *r=value;return sdk_result(multicast_socket((uintptr_t)peer(descriptor),option==IPV6_JOIN_GROUP,(const uint8_t*)&r->ipv6mr_multiaddr,23,r->ipv6mr_interface));}


#endif
 if(!peer(descriptor) || level!=SOL_SOCKET || (option!=SO_RCVTIMEO && option!=SO_SNDTIMEO) || size!=sizeof(struct timeval)){errors++;errno=EINVAL;return -1;}
 const struct timeval *t=value;int64_t ms=(int64_t)t->tv_sec*1000+t->tv_usec/1000;
 if(t->tv_sec<0 || t->tv_usec<0 || t->tv_usec>=1000000 || ms>2147483647){errors++;errno=EINVAL;return -1;}
 if(option==SO_RCVTIMEO)receive_timeouts[descriptor-20]=(int)ms;else send_timeouts[descriptor-20]=(int)ms;return 0;
}
ssize_t lwip_send(int descriptor,const void *data,size_t size,int flags){return sdk_result(send_socket((uintptr_t)peer(descriptor),data,(int)size,flags,send_timeouts[descriptor-20]));}
ssize_t lwip_recv(int descriptor,void *data,size_t size,int flags){return sdk_result(receive_socket((uintptr_t)peer(descriptor),data,(int)size,flags==MSG_PEEK?2:flags,receive_timeouts[descriptor-20]));}
ssize_t lwip_sendto(int descriptor,const void *data,size_t count,int flags,const struct sockaddr *to,socklen_t size){uint8_t bytes[16]={0};int family,port;uint32_t scope;if(unpack(to,size,bytes,&family,&scope,&port)<0)return -1;return sdk_result(send_to((uintptr_t)peer(descriptor),data,(int)count,flags,bytes,family,scope,port,send_timeouts[descriptor-20]));}
ssize_t lwip_recvfrom(int descriptor,void *data,size_t count,int flags,struct sockaddr *from,socklen_t *size){uint8_t bytes[16]={0};int family,port;uint32_t scope;int n=receive_from((uintptr_t)peer(descriptor),data,(int)count,flags==MSG_PEEK?2:flags,bytes,&family,&scope,&port,receive_timeouts[descriptor-20]);if(n<0)return sdk_result(n);if(pack(from,size,bytes,family,scope,port)<0)return -1;return n;}
int lwip_getpeername(int descriptor,struct sockaddr *address,socklen_t *size){uint8_t bytes[16]={0};int family,port;uint32_t scope;int n=endpoint_socket((uintptr_t)peer(descriptor),1,bytes,&family,&scope,&port);return n<0?sdk_result(n):pack(address,size,bytes,family,scope,port);}
int lwip_getsockname(int descriptor,struct sockaddr *address,socklen_t *size){uint8_t bytes[16]={0};int family,port;uint32_t scope;int n=endpoint_socket((uintptr_t)peer(descriptor),0,bytes,&family,&scope,&port);return n<0?sdk_result(n):pack(address,size,bytes,family,scope,port);}
int lwip_ioctl(int descriptor,long command,void *arg){if(command!=(long)FIONREAD){errors++;errno=EINVAL;return -1;}*(int*)arg=available_socket((uintptr_t)peer(descriptor));return 0;}
/* The adapter switches a socket to non-blocking around a connect; these peers connect at once. */
static int descriptor_flags[8];
int lwip_fcntl(int descriptor,int command,int value){if(!peer(descriptor)){errno=EBADF;return -1;}if(command==F_GETFL)return descriptor_flags[descriptor-20];if(command==F_SETFL){descriptor_flags[descriptor-20]=value;return 0;}errors++;errno=EINVAL;return -1;}
int lwip_getsockopt(int descriptor,int level,int option,void *value,socklen_t *size){if(!peer(descriptor) || level!=SOL_SOCKET || option!=SO_ERROR || !value || !size || *size!=sizeof(int)){errors++;errno=EINVAL;return -1;}*(int*)value=0;return 0;}
int lwip_shutdown(int descriptor,int how){return sdk_result(shutdown_socket((uintptr_t)peer(descriptor),how));}
int lwip_listen(int descriptor,int backlog){return sdk_result(listen_socket((uintptr_t)peer(descriptor),backlog));}
int lwip_accept(int descriptor,struct sockaddr *address,socklen_t *size){
 uintptr_t result=0;int e=accept_socket((uintptr_t)peer(descriptor),receive_timeouts[descriptor-20],&result);if(e<0)return sdk_result(e);Peer *child=(Peer*)result;int index=(int)(child-peers);send_timeouts[index]=receive_timeouts[index]=0;
 if(address && size){if(pack(address,size,child->remote,child->family,child->scope,child->remote_port)<0){child->used=0;return -1;}}
 return 20+index;
}

#if LWIP_SOCKET_SELECT
int lwip_select(int maxfd,fd_set *readset,fd_set *writeset,fd_set *errorset,struct timeval *timeout){
 if(maxfd<1)return sdk_result(-10022);
 int count=0;
 for(int fd=0;fd<maxfd;fd++){
  fd_set *sets[3]={readset,writeset,errorset};
  for(int mode=0;mode<3;mode++)if(sets[mode] && FD_ISSET(fd,sets[mode])){
   Peer *p=peer(fd);if(!p)return sdk_result(-10038);
   int micros=timeout?(int)(timeout->tv_sec*1000000+timeout->tv_usec):-1;
   int ready=poll_socket((uintptr_t)p,micros,mode);if(ready<0)return sdk_result(ready);
   if(ready>1)return sdk_result(-10014);
   if(ready)count++;else FD_CLR(fd,sets[mode]);
  }
 }
 return count;
}

#endif
