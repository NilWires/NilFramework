#include <stdint.h>
#ifndef BENCH_COMPUTE
#define BENCH_COMPUTE hex_bench_compute_gcc
#define BENCH_GPIO hex_bench_gpio_gcc
#endif
extern int32_t hex_gpio_write(int32_t,int32_t);
uint32_t BENCH_COMPUTE(uint32_t x,int count)
{
    for(int i=0;i<count;i++) { x^=x<<13; x^=x>>17; x^=x<<5; }
    return x;
}
int32_t BENCH_GPIO(int count)
{
    int error=0;
    for(int i=0;i<count;i++) error|=hex_gpio_write(25,i&1);
    return error;
}
