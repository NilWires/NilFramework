#ifndef NILFRAMEWORK_X509_H
#define NILFRAMEWORK_X509_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
/* Optional DER syntax/key decoder, NOT trust, signature or TLS validation.
   Input buffers are borrowed synchronously. No callback retains GC pointers.
   kind 0=certificate, 1=unencrypted private key. Success=0, failure<0.
   A private-key callback must clear transient native secret storage. */
typedef struct {int (*validate)(int kind,const uint8_t *der,int length);} HexX509Ops;
int hex_x509_init(uint32_t version,const HexX509Ops *);
int32_t hex_x509_validate(int32_t kind,const uint8_t *der,int32_t length);
/* Optional portable adapter; build it with the pinned BearSSL decoder sources. */
int hex_x509_bearssl_init(void);
#ifdef __cplusplus
}
#endif
#endif
