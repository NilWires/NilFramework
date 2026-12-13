#include "nilframework_x509.h"
#include "../native-events/model.c"
static int calls[2];
extern int32_t x509_model_core_validate(int32_t,const uint8_t *,int32_t);
int32_t hex_x509_validate(int32_t kind,const uint8_t *der,int32_t length){if(kind>=0 && kind<2)calls[kind]++;return x509_model_core_validate(kind,der,length);}
int x509_model_calls(int kind){return kind>=0 && kind<2?calls[kind]:-1;}
int run_x509(void){static int ready;if(!ready){if(hex_x509_init(0,0)!=-2)return 1;
#ifndef X509_MODEL_UNAVAILABLE
 if(hex_x509_bearssl_init()!=0 || hex_x509_bearssl_init()!=-3)return 2;
#endif
 ready=1;}return run_events();}
