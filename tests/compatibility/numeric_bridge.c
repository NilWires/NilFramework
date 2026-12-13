#include <stdint.h>
double hex_numeric_real(double a,double b) { return a+b/2; }
float hex_numeric_single(float a,float b) { return a*1.25f+b; }
uint64_t hex_numeric_wide(uint64_t a,uint64_t b) { return (a*3)^b; }
void hex_numeric_byref(int64_t *a,double *b) { *a=(int64_t)((uint64_t)*a+7); *b*=2; }
uint64_t hex_numeric_array(uint64_t *values,int count) { uint64_t sum=0; for(int i=0;i<count;i++) sum+=values[i]; values[0]+=9; return sum; }
#if defined(__arm__)
void abort(void) { __builtin_trap(); }
int __aeabi_idiv0(int value) { (void)value; __builtin_trap(); }
int64_t __aeabi_ldiv0(int64_t value) { (void)value; __builtin_trap(); }
#endif
