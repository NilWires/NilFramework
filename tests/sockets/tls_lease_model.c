#include "nilframework_socket_poll.h"
#include "nilframework_socket_tls.h"
#include "model.c"
/* The shared peer fixture also defines its unrelated managed-entry harness.
   This native-only test must never execute that harness. */
int32_t ha_entry(HaContext *context){(void)context;__builtin_trap();}
int run_tls_leases(void){if(!initialized){if(hex_sockets_init(1,&ops) || hex_socket_server_init(1,&server_ops) || hex_socket_options_init(1,&option_ops))return 1;initialized=1;}
 uint8_t address[4]={127,0,0,1},data[4]={1,2,3,0},output[4]={0};int socket=hex_socket_open(2,1,6);if(socket<1 || hex_socket_tls_acquire(socket)!=-10057)return 2;if(hex_socket_connect(socket,address,2,0,443))return 3;int key=hex_socket_tls_acquire(socket);if(key<1 || hex_socket_tls_acquire(socket)!=-10035 || hex_socket_poll(socket,0,0)!=-10035 || hex_socket_set_boolean_option(socket,6,1,1)!=-10035)return 4;
 if(hex_socket_close(socket)!=-10035 || hex_socket_send(socket,data,0,3,0,100)!=-10035 || hex_socket_receive(socket,output,0,4,0,100)!=-10035 || hex_socket_shutdown(socket,2)!=-10035 || hex_socket_available(socket)!=-10035 || hex_socket_bind(socket,address,2,0,443)!=-10035 || hex_socket_connect(socket,address,2,0,443)!=-10035)return 5;
 if(hex_socket_tls_send(key,data,3,0)!=-10022 || hex_socket_tls_receive(key,output,4,-1)!=-10022 || hex_socket_tls_send(key,0,1,100)!=-10022)return 6;
 if(hex_socket_tls_send(key,data,3,100)!=2 || hex_socket_tls_send(key,data+2,1,100)!=1 || hex_socket_tls_available(key)!=4 || hex_socket_tls_receive(key,output,4,100)!=2 || output[0]!=9 || output[1]!=8)return 7;
 if(hex_socket_tls_release(key) || hex_socket_set_boolean_option(socket,6,1,1) || hex_socket_tls_send(key,data,1,100)!=-10038 || hex_socket_tls_release(key)!=-10038)return 8;int next=hex_socket_tls_acquire(socket);if(next<=key || hex_socket_tls_receive(key,output,4,100)!=-10038 || hex_socket_close(socket)!=-10035 || hex_socket_tls_release(next))return 9;if(hex_socket_receive(socket,output,0,4,0,100)!=2 || output[0]!=7 || output[1]!=6 || hex_socket_shutdown(socket,2) || hex_socket_tls_acquire(socket)!=-10057 || hex_socket_close(socket))return 10;
 socket=hex_socket_open(2,2,17);if(socket<1 || hex_socket_tls_acquire(socket)!=-10045 || hex_socket_close(socket))return 11;
 int parent=hex_socket_open(2,1,6);if(parent<1 || hex_socket_bind(parent,address,2,0,443) || hex_socket_listen(parent,1))return 12;socket=hex_socket_accept(parent,100);key=hex_socket_tls_acquire(socket);if(socket<1 || key<1 || hex_socket_close(socket)!=-10035 || hex_socket_tls_release(key))return 13;fault=2;if(hex_socket_close(socket)!=-10055 || hex_socket_tls_acquire(socket)!=-10038 || hex_socket_set_boolean_option(socket,6,1,1)!=-10038 || hex_socket_close(socket) || hex_socket_close(parent))return 14;
 for(int i=0;i<8;i++)if(peers[i].used)return 15;return errors || fault?16:0;
}
