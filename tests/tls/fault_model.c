#define TLS_MODEL_CUSTOM_INIT 1
#include "managed_model.c"
static int fail_close,fail_open,bad_write;
void tls_fault_mode(int mode){fail_close=mode==1 || mode==2;fail_open=mode==2;bad_write=mode==3;}
static int fault_open(const HexTlsConfig *config,int lease,uintptr_t *handle){int result=open_client(config,lease,handle);if(!result && fail_open){fail_open=0;return -8;}return result;}
static int fault_close(uintptr_t handle){if(fail_close){fail_close=0;return -8;}return close_client(handle);}
static int fault_write(uintptr_t handle,const uint8_t *data,int length,int timeout,int *count){int result=write_client(handle,data,length,timeout,count);if(!result && bad_write){bad_write=0;return 1;}return result;}
int tls_model_install(void){HexTlsOps value={1,fault_open,fault_close,read_client,fault_write,available_client,handshake_client};return hex_tls_init(2,&value);}
