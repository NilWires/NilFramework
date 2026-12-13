#include "nilframework_files.h"
#include <limits.h>
enum { ARG=-2,BUSY=-3,HANDLE=-4,UNSUPPORTED=-6,IO=-8,LIMIT=-9 };
typedef struct {uintptr_t native;int token;} FileSlot;
static FileSlot slots[8];
static HexFileOps ops;
static int installed,serial;
int hex_files_init(uint32_t version,const HexFileOps *provider){
 for(int i=0;i<8;i++)if(slots[i].token)return BUSY;
 if(version!=1 || !provider || !provider->open || !provider->close || !provider->read || !provider->write || !provider->seek || !provider->length || !provider->resize || !provider->flush || !provider->attributes || !provider->remove)return ARG;
 ops=*provider;installed=1;return 0;
}
static int path(const uint8_t *bytes,int count,char *out){
 if(!bytes || count<1 || count>255)return ARG;
 for(int i=0;i<count;i++){if(bytes[i]==0)return ARG;out[i]=(char)bytes[i];}out[count]=0;return 0;
}
static FileSlot *lookup(int token){for(int i=0;i<8;i++)if(token>0 && slots[i].token==token)return &slots[i];return NULL;}
int32_t hex_file_open(const uint8_t *bytes,int32_t count,int32_t mode,int32_t access,int32_t share){
 char name[256];int e=path(bytes,count,name);if(e<0)return e;
 if(mode<1 || mode>6 || access<1 || access>3 || (share&~3))return ARG;
 if(!installed)return UNSUPPORTED;
 if(serial==INT_MAX)return LIMIT;
 FileSlot *slot=NULL;for(int i=0;i<8;i++)if(!slots[i].token){slot=&slots[i];break;}if(!slot)return LIMIT;
 uintptr_t h=0;e=ops.open(name,mode,access,share,&h);if(e<0)return e;
 slot->native=h;slot->token=++serial;return slot->token;
}
int32_t hex_file_close(int32_t token){FileSlot *s=lookup(token);if(!s)return HANDLE;uintptr_t h=s->native;*s=(FileSlot){0};return ops.close(h);}
static int range(const void *p,int offset,int count){return offset>=0 && count>=0 && offset<=INT_MAX-count && (!count || p);}
int32_t hex_file_read(int32_t token,uint8_t *p,int32_t offset,int32_t count){FileSlot *s=lookup(token);if(!s)return HANDLE;if(!range(p,offset,count))return ARG;if(!count)return 0;int n=ops.read(s->native,p+offset,count);return n>count?IO:n;}
int32_t hex_file_write(int32_t token,const uint8_t *p,int32_t offset,int32_t count){FileSlot *s=lookup(token);if(!s)return HANDLE;if(!range(p,offset,count))return ARG;if(!count)return 0;int n=ops.write(s->native,p+offset,count);return n>count?IO:n;}
int32_t hex_file_seek(int32_t token,int32_t offset,int32_t origin){FileSlot *s=lookup(token);if(!s)return HANDLE;if(origin<0 || origin>2)return ARG;return ops.seek(s->native,offset,origin);}
int32_t hex_file_length(int32_t token){FileSlot *s=lookup(token);return s?ops.length(s->native):HANDLE;}
int32_t hex_file_resize(int32_t token,int32_t size){FileSlot *s=lookup(token);if(!s)return HANDLE;return size<0?ARG:ops.resize(s->native,size);}
int32_t hex_file_flush(int32_t token){FileSlot *s=lookup(token);return s?ops.flush(s->native):HANDLE;}
int32_t hex_file_attributes(const uint8_t *p,int32_t count,int32_t set,int32_t value){char name[256];int e=path(p,count,name);if(e<0)return e;if(set!=0 && set!=1)return ARG;return installed?ops.attributes(name,set,value):UNSUPPORTED;}
int32_t hex_file_delete(const uint8_t *p,int32_t count){char name[256];int e=path(p,count,name);return e<0?e:installed?ops.remove(name):UNSUPPORTED;}
