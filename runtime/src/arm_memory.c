/* Optional Arm EABI adapters for compiler-generated memory operations. */
#include <stddef.h>

#if defined(__arm__) && defined(__ARM_EABI__)
extern void *memset(void *, int, size_t);
extern void *memcpy(void *restrict, const void *restrict, size_t);
extern void *memmove(void *, const void *, size_t);

void __aeabi_memclr(void *p, size_t n) { (void)memset(p, 0, n); }
void __aeabi_memclr4(void *p, size_t n) { (void)memset(p, 0, n); }
void __aeabi_memclr8(void *p, size_t n) { (void)memset(p, 0, n); }
void __aeabi_memset(void *p, size_t n, int c) { (void)memset(p, c, n); }
void __aeabi_memset4(void *p, size_t n, int c) { (void)memset(p, c, n); }
void __aeabi_memset8(void *p, size_t n, int c) { (void)memset(p, c, n); }
void __aeabi_memcpy(void *restrict p, const void *restrict q, size_t n) { (void)memcpy(p, q, n); }
void __aeabi_memcpy4(void *restrict p, const void *restrict q, size_t n) { (void)memcpy(p, q, n); }
void __aeabi_memcpy8(void *restrict p, const void *restrict q, size_t n) { (void)memcpy(p, q, n); }
void __aeabi_memmove(void *p, const void *q, size_t n) { (void)memmove(p, q, n); }
void __aeabi_memmove4(void *p, const void *q, size_t n) { (void)memmove(p, q, n); }
void __aeabi_memmove8(void *p, const void *q, size_t n) { (void)memmove(p, q, n); }
#endif
