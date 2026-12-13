/* State/protocol/virtual-time models. No device SDK, MMIO or real clock. */
#include <stdint.h>
#include "../../framework/native/nilframework_devices.h"
static int mode,raw,fault,opened,failed,pointer,busy_left,trace_count;
static uint16_t config,threshold_low,threshold_high;
static uint64_t elapsed;
static int32_t trace[65536];
static void emit(int value) { if (trace_count<65536) trace[trace_count++]=value; else failed=1; }
static int bad(void) { failed=1; return -1; }
void device_simulator_reset(void) { mode=raw=fault=opened=failed=pointer=busy_left=trace_count=0; config=0; elapsed=0; threshold_low=0x8000; threshold_high=0x7fff; }
int device_simulator_finish(void) { return opened || failed ? -1 : 0; }
void model_configure(int kind,int value,int error) { mode=kind; raw=value; fault=error; }
int model_count(void) { return trace_count; }
int model_trace(int index) { return index>=0 && index<trace_count ? trace[index] : -1; }
int model_elapsed(void) { return (int)elapsed; }
int32_t hex_delay_microseconds(int32_t microseconds,int32_t allow_thread_yield)
{
    if (microseconds<0 || allow_thread_yield<0 || allow_thread_yield>1) return bad();
    elapsed+=(uint32_t)microseconds; emit(7); emit(microseconds); emit(allow_thread_yield); return 0;
}
int32_t hex_i2c_open(int32_t bus,int32_t address,int32_t speed)
{
    if (opened || bus!=0 || speed!=0 || (mode==4 ? address!=0x23 : mode!=5 || address!=0x48)) return bad();
    opened=1; emit(1); emit(bus); emit(address); emit(speed); return 1;
}
int32_t hex_i2c_close(int32_t handle) { if (handle!=1 || !opened) return bad(); opened=0; emit(2); return 0; }
int32_t hex_i2c_transfer(int32_t handle,const uint8_t *write,int32_t wo,int32_t wc,uint8_t *read,int32_t ro,int32_t rc,int32_t operation,int32_t *transferred)
{
    if (!opened || handle!=1 || !transferred || wo<0 || ro<0 || wc<0 || rc<0 || wc>3 || rc>2 || operation<0 || operation>2 || (wc && !write) || (rc && !read)) return bad();
    emit(3); emit(operation); emit(wc); emit(rc); for(int i=0;i<wc;i++) emit(write[wo+i]);
    if (mode==4) {
        if (wc && (wc!=1 || rc || operation!=0)) return bad();
        if (rc) {
            if (wc || rc!=2 || operation!=1) return bad();
            read[ro]=(uint8_t)((uint32_t)raw>>8); read[ro+1]=(uint8_t)raw;
        }
    } else if (mode==5) {
        if (wc) {
            pointer=write[wo]; if(pointer<0 || pointer>3 || (wc!=1 && wc!=3)) return bad();
            if (wc==3) {
                uint16_t value=(uint16_t)(((uint16_t)write[wo+1]<<8)|write[wo+2]);
                if(pointer==1) { config=value; busy_left=fault==2 ? 2 : 0; }
                else if(pointer==2) threshold_low=value;
                else if(pointer==3) threshold_high=value;
                else return bad();
            }
        }
        if (rc) {
            if (rc!=2) return bad();
            uint16_t value=pointer==0 ? (uint16_t)raw : pointer==1 ? config : pointer==2 ? threshold_low : threshold_high;
            if(pointer==1) {
                if(fault==1 || busy_left>0) { value&=0x7fff; if(busy_left) --busy_left; }
                else value|=0x8000;
            }
            read[ro]=(uint8_t)(value>>8); read[ro+1]=(uint8_t)value;
        }
    } else return bad();
    for(int i=0;i<rc;i++) emit(read[ro+i]);
    *transferred=wc+rc; emit(1); emit(*transferred); return 1;
}
/* A polling scenario must never touch GPIO or register callbacks. */
int32_t hex_gpio_count(void) { return bad(); }
int32_t hex_gpio_supported(int32_t pin,int32_t pin_mode) { (void)pin;(void)pin_mode;return bad(); }
int32_t hex_gpio_open(int32_t pin,int32_t pin_mode) { (void)pin;(void)pin_mode;return bad(); }
int32_t hex_gpio_close(int32_t pin) { (void)pin;return bad(); }
int32_t hex_gpio_read(int32_t pin) { (void)pin;return bad(); }
int32_t hex_gpio_write(int32_t pin,int32_t value) { (void)pin;(void)value;return bad(); }
int32_t hex_gpio_mode(int32_t pin,int32_t pin_mode) { (void)pin;(void)pin_mode;return bad(); }

int32_t hex_gpio_irq_configure(int32_t pin,int32_t events) { (void)pin; (void)events; return bad(); }
