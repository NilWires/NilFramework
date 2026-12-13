#ifndef NILFRAMEWORK_ENTROPY_H
#define NILFRAMEWORK_ENTROPY_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
/* Optional boot-lifetime provider; no runtime/board ABI changes. Calls are
 * serialized on the registered owner, outside ISR. fill128 must finish in a
 * bounded time, return 0 or a negative error, and must not call managed code.
 * Production providers must supply fresh entropy, never clock/PRNG fallback.
 * No claim of hardware entropy is made by registering a model fixture. */
enum { HX_ENTROPY_ARGUMENT=-2,HX_ENTROPY_BUSY=-3,HX_ENTROPY_UNSUPPORTED=-6,HX_ENTROPY_IO=-8 };
typedef struct {
 uint32_t version;
 int (*owner)(void *);
 int (*fill128)(void *,uint32_t words[4]);
 void *state;
} HexEntropyConfig;
int hex_entropy_init(const HexEntropyConfig *);
int32_t hex_entropy_words(uint32_t *,uint32_t *,uint32_t *,uint32_t *);
#ifdef __cplusplus
}
#endif
#endif
