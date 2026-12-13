#if defined(__arm__)
.syntax unified
.thumb
.text
.global hex_native_mixadd
.type hex_native_mixadd,%function
.thumb_func
hex_native_mixadd:
    adds r0,r0,r1
    bx lr
#elif defined(__x86_64__)
.text
.globl hex_native_mixadd
hex_native_mixadd:
    leal (%rcx,%rdx),%eax
    retq
#else
#error Unsupported model architecture
#endif
