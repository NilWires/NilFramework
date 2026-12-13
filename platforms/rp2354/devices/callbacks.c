#include "nilframework_rp2354_callbacks.h"
#include "pico.h"
static int allowed(HaContext *c,void *state)
{
    (void)c;(void)state;
    uint32_t primask,basepri,ipsr;
    __asm__ volatile("mrs %0, primask":"=r"(primask));
    __asm__ volatile("mrs %0, basepri":"=r"(basepri));
    __asm__ volatile("mrs %0, ipsr":"=r"(ipsr));
    return get_core_num()==0 && !primask && !basepri && !ipsr;
}
HaCallbackStatus hex_rp2354_callbacks_bind(HaContext *c,HaCallbackRegistry *r)
{
    return ha_callbacks_bind(c,r,allowed,NULL);
}
