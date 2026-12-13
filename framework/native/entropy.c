#include "nilframework_entropy.h"
#include <stddef.h>
static HexEntropyConfig config;
static int ready;
static void wipe(uint32_t words[4]){volatile uint32_t *p=words;for(int i=0;i<4;i++)p[i]=0;}
int hex_entropy_init(const HexEntropyConfig *c){
 if(!c || c->version!=1 || !c->owner || !c->fill128)return HX_ENTROPY_ARGUMENT;
 if(c->owner(c->state)!=1)return HX_ENTROPY_BUSY;
 if(ready)return config.owner==c->owner && config.fill128==c->fill128 && config.state==c->state?0:HX_ENTROPY_BUSY;
 config=*c;ready=1;return 0;
}
int32_t hex_entropy_words(uint32_t *a,uint32_t *b,uint32_t *c,uint32_t *d){
 if(!a || !b || !c || !d)return HX_ENTROPY_ARGUMENT;
 *a=*b=*c=*d=0;
 if(!ready)return HX_ENTROPY_UNSUPPORTED;
 if(config.owner(config.state)!=1)return HX_ENTROPY_BUSY;
 uint32_t words[4]={0};int e=config.fill128(config.state,words);
 if(e!=0){wipe(words);return e<0?e:HX_ENTROPY_IO;}
 *a=words[0];*b=words[1];*c=words[2];*d=words[3];wipe(words);return 0;
}
