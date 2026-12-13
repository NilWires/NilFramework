#include "math_bridge.h"
#if NILFRAMEWORK_NATIVE_PROJECT != 1
#error Missing native project definition
#endif
extern "C" int32_t hex_native_compute(int32_t left,int32_t right) {return hex_native_mixadd(left*3,right);}
