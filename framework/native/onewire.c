#include "nilframework_onewire.h"
#include <limits.h>
static HexOneWireOps ops;static int ready,serial,token,quarantine;static uintptr_t handle;
enum {ARG=-2,BUSY=-3,HANDLE=-4,UNSUPPORTED=-6,IO=-8,LIMIT=-9,CLEANUP=-11};
int hex_onewire_init(uint32_t version,const HexOneWireOps *value){if(ready)return BUSY;if(version!=1 || !value || !value->open || !value->reset || !value->bit || !value->byte || !value->close)return ARG;ops=*value;ready=1;return 0;}
static int close_live(void){int e=ops.close(handle);if(e<0){quarantine=1;return e;}handle=0;token=0;quarantine=0;return 0;}
int32_t hex_onewire_open(void){if(!ready)return UNSUPPORTED;if(quarantine && close_live()<0)return CLEANUP;if(token)return BUSY;if(serial==INT_MAX)return LIMIT;uintptr_t acquired=0;int e=ops.open(&acquired);if(e<0){if(acquired){handle=acquired;token=++serial;if(close_live()<0)return CLEANUP;}return e;}if(!acquired)return IO;handle=acquired;token=++serial;return token;}
static int valid(int id){return id>0 && token==id && !quarantine;}
int32_t hex_onewire_reset(int32_t id){if(!valid(id))return HANDLE;int e=ops.reset(handle);return e>1?IO:e;}
int32_t hex_onewire_bit(int32_t id,int32_t value){if(!valid(id))return HANDLE;if(value<0 || value>1)return ARG;int e=ops.bit(handle,value);return e>1?IO:e;}
int32_t hex_onewire_byte(int32_t id,int32_t value){if(!valid(id))return HANDLE;if(value<0 || value>255)return ARG;int e=ops.byte(handle,value);return e>255?IO:e;}
int32_t hex_onewire_close(int32_t id){if(id<=0 || id>serial)return HANDLE;if(id!=token)return 0;return close_live();}
