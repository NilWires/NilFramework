/* Explicit deterministic fixture, not an entropy implementation for firmware. */
#include "nilframework_entropy.h"
static int owner_enabled=1,mode;static unsigned serial;
static int owner(void *s){(void)s;return owner_enabled;}
static int fill(void *s,uint32_t words[4]){(void)s;words[0]=UINT32_C(0x00112233)^(++serial);words[1]=UINT32_C(0x66774455);words[2]=UINT32_C(0xbbaa9988);words[3]=UINT32_C(0xffeeddcc);return mode==1?HX_ENTROPY_IO:mode==2?1:mode==3?HX_ENTROPY_UNSUPPORTED:0;}
int model_entropy_initialize(void){owner_enabled=1;mode=0;serial=0;HexEntropyConfig c={1,owner,fill,0};return hex_entropy_init(&c);}
void model_entropy_mode(int value){mode=value;}void model_entropy_owner(int value){owner_enabled=value;}
int model_entropy_contracts(void){
 if(model_entropy_initialize())return 1;
 uint32_t a=1,b=2,c=3,d=4;owner_enabled=0;
 if(hex_entropy_words(&a,&b,&c,&d)!=HX_ENTROPY_BUSY||a||b||c||d)return 2;
 owner_enabled=1;mode=1;a=b=c=d=9;
 if(hex_entropy_words(&a,&b,&c,&d)!=HX_ENTROPY_IO||a||b||c||d)return 3;
 mode=2;if(hex_entropy_words(&a,&b,&c,&d)!=HX_ENTROPY_IO||a||b||c||d)return 4;
 if(hex_entropy_words(0,&b,&c,&d)!=HX_ENTROPY_ARGUMENT)return 5;
 HexEntropyConfig wrong={2,owner,fill,0};if(hex_entropy_init(&wrong)!=HX_ENTROPY_ARGUMENT)return 6;
 wrong.version=1;wrong.state=&wrong;if(hex_entropy_init(&wrong)!=HX_ENTROPY_BUSY)return 7;
 mode=0;return 0;
}
