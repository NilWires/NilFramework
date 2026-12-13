#include "nilframework_x509.h"
static HexX509Ops ops;static int ready;
int hex_x509_init(uint32_t version,const HexX509Ops *value){if(ready)return -3;if(version!=1 || !value || !value->validate)return -2;ops=*value;ready=1;return 0;}
int32_t hex_x509_validate(int32_t kind,const uint8_t *der,int32_t length){if(kind<0 || kind>1 || !der || length<1 || length>16384)return -2;if(!ready)return -6;int result=ops.validate(kind,der,length);return result<=0?result:-8;}
