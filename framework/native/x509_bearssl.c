#include "nilframework_x509.h"
#include "bearssl_x509.h"
static void clear(void *buffer,unsigned long length){volatile unsigned char *p=(volatile unsigned char *)buffer;while(length--)*p++=0;}
static int validate(int kind,const uint8_t *der,int length){if(kind==0){br_x509_decoder_context decoder;br_x509_decoder_init(&decoder,0,0);br_x509_decoder_push(&decoder,der,(size_t)length);int result=br_x509_decoder_last_error(&decoder);clear(&decoder,sizeof(decoder));return result?-8:0;}br_skey_decoder_context decoder;br_skey_decoder_init(&decoder);br_skey_decoder_push(&decoder,der,(size_t)length);int result=br_skey_decoder_last_error(&decoder);clear(&decoder,sizeof(decoder));return result?-8:0;}
int hex_x509_bearssl_init(void){HexX509Ops value={validate};return hex_x509_init(1,&value);}
