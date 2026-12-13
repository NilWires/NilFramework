#include <stdint.h>
#include <stddef.h>
#include "nilframework_socket_options.h"
static int accept_http(const unsigned char *,size_t);
#define TLS_MODEL_ACCEPT_REQUEST(data,n) accept_http(data,n)
#define TLS_MODEL_CUSTOM_INIT 1
#define TLS_MODEL_RESPONSE "HTTP/1.1 200 OK\r\nContent-Length: 11\r\nConnection: close\r\n\r\nhello world"
#include "../samples-ssl/model.c"
static unsigned char http_request[4096];
static size_t http_length;
static int accept_http(const unsigned char *data,size_t count){
 if(requests)return -1;
 if(count>sizeof(http_request) || http_length>sizeof(http_request)-count)return -1;
 memcpy(http_request+http_length,data,count);http_length+=count;
 if(http_length<4 || memcmp(http_request+http_length-4,"\r\n\r\n",4))return 0;
 const char prefix[]="GET / HTTP/1.1\r\n";
 if(http_length<sizeof(prefix)-1 || memcmp(http_request,prefix,sizeof(prefix)-1))return -1;
 const char host[]="Host: global-root-ca.chain-demos.digicert.com\r\n";
 int found=0;for(size_t i=sizeof(prefix)-1;i+sizeof(host)-1<=http_length;i++)if(!memcmp(http_request+i,host,sizeof(host)-1))found=1;
 http_length=0;return found?1:-1;
}
static int http_option(uintptr_t socket,int level,int name,int value){
 if(socket!=1 || !opened)return -10038;
 if(level==65535 && name==4 && value==1)return 0;
 if(level==65535 && name==8 && value==0)return 0;
 if(level==6 && name==1 && value==1)return 0;
 return -10022;
}
int tls_model_install(void){HexSocketOptionOps options={http_option};return hex_socket_options_init(1,&options) || hex_tls_bearssl_init();}
