#include "nilframework_pulse.h"
#include <limits.h>
enum {ARG=-2,BUSY=-3,HANDLE=-4,UNSUPPORTED=-6,IO=-8,LIMIT=-9,CLEANUP=-11};
static HexPulseOps ops;static HexPulseGpioOps gpio_ops;static int ready,serial,gpio_ready;
typedef struct {int token,a,b,running,poison,quarantine,borrowed;uintptr_t handle;} Slot;static Slot slots[8];
int hex_pulse_init(uint32_t version,const HexPulseOps *value){if(ready)return BUSY;if(version!=1 || !value || value->capacity<0 || value->capacity>8 || !value->open || !value->start || !value->stop || !value->read || !value->close)return ARG;ops=*value;ready=1;return 0;}
static Slot *find(int token){for(int i=0;i<8;i++)if(token>0 && slots[i].token==token)return &slots[i];return 0;}
static int close_slot(Slot *slot){int e=ops.close(slot->handle);if(e<0){slot->quarantine=1;return e;}*slot=(Slot){0};return 0;}
int hex_pulse_gpio_init(uint32_t version,const HexPulseGpioOps *value){if(!ready || !ops.capacity)return UNSUPPORTED;if(gpio_ready)return BUSY;if(version!=1 || !value || !value->open)return ARG;for(int i=0;i<8;i++)if(slots[i].token)return BUSY;gpio_ops=*value;gpio_ready=1;return 0;}
static int open_slot(int a,int b,int borrowed){if(!ready || !ops.capacity || (borrowed && !gpio_ready))return UNSUPPORTED;if(a<0 || a>255 || b< -1 || b>255 || a==b)return ARG;if(serial==INT_MAX)return LIMIT;for(int i=0;i<8;i++)if(slots[i].quarantine && close_slot(&slots[i])<0)return CLEANUP;
 Slot *free=0;int count=0;for(int i=0;i<8;i++){Slot *s=&slots[i];if(s->token){count++;if(a==s->a || a==s->b || (b>=0 && (b==s->a || b==s->b)))return BUSY;}else if(!free)free=s;}if(count>=ops.capacity || !free)return LIMIT;
 uintptr_t handle=0;int e=borrowed?gpio_ops.open(a,&handle):ops.open(a,b,&handle);if(e<0){if(handle){*free=(Slot){.token=++serial,.a=a,.b=b,.handle=handle,.borrowed=borrowed};if(close_slot(free)<0)return CLEANUP;}return e;}if(!handle)return IO;*free=(Slot){.token=++serial,.a=a,.b=b,.handle=handle,.borrowed=borrowed};return free->token;}
int32_t hex_pulse_open(int32_t a,int32_t b){return open_slot(a,b,0);}
int32_t hex_pulse_open_gpio(int32_t pin){return open_slot(pin,-1,1);}
int32_t hex_pulse_gpio_recover(int32_t pin){if(pin<0 || pin>255)return ARG;for(int i=0;i<8;i++)if(slots[i].token && slots[i].borrowed && slots[i].a==pin){if(!slots[i].quarantine)return BUSY;int e=close_slot(&slots[i]);if(e<0)return e;}return 0;}
static int usable(Slot *s){return s && !s->poison && !s->quarantine;}
int32_t hex_pulse_state(int32_t token){Slot *s=find(token);return usable(s)?s->running:HANDLE;}
int32_t hex_pulse_start(int32_t token,int32_t polarity,int32_t filter){Slot *s=find(token);if(!usable(s))return HANDLE;if(polarity<0 || polarity>2 || filter<0 || filter>1023)return ARG;if(s->running)return BUSY;int e=ops.start(s->handle,polarity,filter);if(e<0){s->poison=1;return e;}s->running=1;return 0;}
int32_t hex_pulse_stop(int32_t token){Slot *s=find(token);if(!usable(s))return HANDLE;if(!s->running)return BUSY;int e=ops.stop(s->handle);if(e<0){s->poison=1;return e;}s->running=0;return 0;}
int32_t hex_pulse_read(int32_t token,int32_t reset,int64_t *count,int64_t *ticks){if(!count || !ticks)return ARG;*count=*ticks=0;Slot *s=find(token);if(!usable(s))return HANDLE;if(reset<0 || reset>1)return ARG;HexPulseSnapshot value={0};int e=ops.read(s->handle,reset,&value);if(e<0){if(reset)s->poison=1;return e;}if(value.ticks<0){if(reset)s->poison=1;return IO;}*count=value.count;*ticks=value.ticks;return 0;}
int32_t hex_pulse_close(int32_t token){Slot *s=find(token);if(!s)return token>0 && token<=serial?0:HANDLE;return close_slot(s);}
