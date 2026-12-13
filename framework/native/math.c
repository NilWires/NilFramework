/* Optional framework libm boundary. Only reachable wrappers are linked.
   Runtime bodies/layout stay unchanged. Use the target SDK's math library. */
#include <math.h>
#include "nilframework_runtime.h"
double ha_math_exp(HaContext *context,double value){(void)context;return exp(value);}
double ha_math_log(HaContext *context,double value){(void)context;return log(value);}
double ha_math_sqrt(HaContext *context,double value){(void)context;return sqrt(value);}
double ha_math_pow(HaContext *context,double value,double exponent){(void)context;return pow(value,exponent);}
