#include "nilframework_sdcard.h"
#include <limits.h>
enum {ARG=-2,BUSY=-3,HANDLE=-4,UNSUPPORTED=-6,IO=-8,LIMIT=-9,CLEANUP=-11};
typedef struct {int token,slot,mounted,quarantine,closing;uintptr_t handle;} Slot;
static Slot slots[3];static HexSdCardOps ops;static int ready,serial;
int hex_sdcard_init(uint32_t version,const HexSdCardOps *value){if(ready)return BUSY;if(version!=1 || !value || value->capacity<0 || value->capacity>3 || !value->open || !value->mount || !value->unmount || !value->close)return ARG;ops=*value;ready=1;return 0;}
static Slot *find(int token){for(int i=0;i<3;i++)if(token>0 && slots[i].token==token)return &slots[i];return 0;}
static int close_slot(Slot *s){s->closing=1;int result=ops.close(s->handle);if(result<0)return result;*s=(Slot){0};return 0;}
int32_t hex_sdcard_open(int32_t slot,int32_t interface,int32_t width,int32_t bus,int32_t chip_select){if(slot<0 || slot>2 || interface<0 || interface>2)return ARG;if((interface==0 && (width || bus || chip_select)) || (interface==1 && ((width!=1 && width!=4) || bus || chip_select)) || (interface==2 && (width || bus<1 || bus>255 || chip_select<0 || chip_select>255)))return ARG;if(!ready || !ops.capacity)return UNSUPPORTED;if(serial==INT_MAX)return LIMIT;
 for(int i=0;i<3;i++)if(slots[i].quarantine && close_slot(&slots[i])<0)return CLEANUP;
 Slot *free=0;int count=0;for(int i=0;i<3;i++){Slot *s=&slots[i];if(s->token){count++;if(s->slot==slot)return BUSY;}else if(!free)free=s;}if(count>=ops.capacity || !free)return LIMIT;
 HexSdCardConfig config={slot,interface,width,bus,chip_select};uintptr_t handle=0;int result=ops.open(&config,&handle);if(result<0){if(handle){*free=(Slot){.token=++serial,.slot=slot,.quarantine=1,.handle=handle};if(close_slot(free)<0)return CLEANUP;}return result;}if(!handle)return IO;*free=(Slot){.token=++serial,.slot=slot,.handle=handle};return free->token;}
int32_t hex_sdcard_state(int32_t token){Slot *s=find(token);return s && !s->quarantine?s->mounted:HANDLE;}
int32_t hex_sdcard_mount(int32_t token){Slot *s=find(token);if(!s || s->quarantine || s->closing)return HANDLE;if(s->mounted)return BUSY;int result=ops.mount(s->handle);if(result<0)return result;s->mounted=1;return 0;}
int32_t hex_sdcard_unmount(int32_t token){Slot *s=find(token);if(!s || s->quarantine || s->closing)return HANDLE;if(!s->mounted)return BUSY;int result=ops.unmount(s->handle);if(result<0)return result;s->mounted=0;return 0;}
int32_t hex_sdcard_close(int32_t token){Slot *s=find(token);if(!s)return HANDLE;if(s->mounted)return BUSY;return close_slot(s);}
