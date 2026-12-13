/* IEEE-754 binary64 rounding, independent of host rounding mode and libm.
 * Returns NaN/Infinity unchanged and preserves negative zero. */
#include "nilframework_runtime.h"
#if defined(_WIN32)
__declspec(selectany) int _fltused=0; /* Freestanding Windows host validation. */
#endif
static double integral(double value, int mode)
{
    union { double d; uint64_t u; } bits = {value};
    uint64_t sign=bits.u>>63, magnitude=bits.u&UINT64_C(0x7fffffffffffffff);
    int exponent=(int)(magnitude>>52)-1023;
    if (exponent>=52 || !magnitude) return value;
    if (exponent<0) {
        int increase=mode==1 ? magnitude>UINT64_C(0x3fe0000000000000) : mode==2 ? sign!=0 : mode==3 ? !sign : 0;
        bits.u=(sign<<63) | (increase ? UINT64_C(0x3ff0000000000000) : 0); return bits.d;
    }
    int shift=52-exponent; uint64_t mask=(UINT64_C(1)<<shift)-1, fraction=magnitude&mask;
    if (!fraction) return value;
    uint64_t half=UINT64_C(1)<<(shift-1); int increase=mode==1 ? fraction>half || (fraction==half && ((magnitude>>shift)&1)) : mode==2 ? sign!=0 : mode==3 ? !sign : 0;
    magnitude&=~mask; if (increase) magnitude+=UINT64_C(1)<<shift;
    bits.u=(sign<<63)|magnitude; return bits.d;
}
double ha_math_round(HaContext *context, double value) { (void)context; return integral(value,1); }
double ha_math_truncate(HaContext *context, double value) { (void)context; return integral(value,0); }
double ha_math_floor(HaContext *context, double value) { (void)context; return integral(value,2); }
double ha_math_ceiling(HaContext *context, double value) { (void)context; return integral(value,3); }
double trunc(double value) { return integral(value,0); }
float truncf(float value) { return (float)integral((double)value,0); }

/* Exact binary long division for the truncating IEEE remainder used by IL rem.
 * Integer significands avoid host libm, rounding-mode and denormal differences. */
double fmod(double x,double y)
{
    union {double d; uint64_t u;} a={x},b={y};
    uint64_t sign=a.u&UINT64_C(0x8000000000000000), ax=a.u&UINT64_C(0x7fffffffffffffff), by=b.u&UINT64_C(0x7fffffffffffffff);
    if (ax>UINT64_C(0x7ff0000000000000)) return x;
    if (by>UINT64_C(0x7ff0000000000000)) return y;
    if (!by || ax==UINT64_C(0x7ff0000000000000)) { a.u=UINT64_C(0x7ff8000000000000); return a.d; }
    if (ax<by) return x;
    if (ax==by) { a.u=sign; return a.d; }
    int ex=(int)(ax>>52)-1023, ey=(int)(by>>52)-1023;
    uint64_t sx=ax&UINT64_C(0xfffffffffffff), sy=by&UINT64_C(0xfffffffffffff);
    if (ax>>52) sx|=UINT64_C(1)<<52;
    else { ex=-1022; while (!(sx&(UINT64_C(1)<<52))) { sx<<=1; --ex; } }
    if (by>>52) sy|=UINT64_C(1)<<52;
    else { ey=-1022; while (!(sy&(UINT64_C(1)<<52))) { sy<<=1; --ey; } }
    while (ex>ey) { if (sx>=sy) sx-=sy; sx<<=1; --ex; }
    if (sx>=sy) sx-=sy;
    if (!sx) { a.u=sign; return a.d; }
    while (!(sx&(UINT64_C(1)<<52))) { sx<<=1; --ex; }
    if (ex>=-1022) a.u=sign|((uint64_t)(ex+1023)<<52)|(sx&UINT64_C(0xfffffffffffff));
    else a.u=sign|(sx>>(-1022-ex));
    return a.d;
}
float fmodf(float x,float y) { return (float)fmod((double)x,(double)y); }

static HaSequence *integer_string(HaContext *c,uint64_t magnitude,int negative)
{
    uint16_t reversed[21]; int32_t count=0;
    do { reversed[count++]=(uint16_t)('0'+magnitude%10u); magnitude/=10u; } while(magnitude);
    if(negative) reversed[count++]='-';
    HaSequence *result=ha_string_repeat(c,0,count);
    if(result) { uint16_t *out=(uint16_t *)(result+1); for(int32_t i=0;i<count;i++) out[i]=reversed[count-i-1]; }
    return result;
}
HaSequence *ha_int64_string(HaContext *c,int64_t value) { return integer_string(c,value<0 ? (uint64_t)(-(value+1))+1u : (uint64_t)value,value<0); }
HaSequence *ha_uint64_string(HaContext *c,uint64_t value) { return integer_string(c,value,0); }
