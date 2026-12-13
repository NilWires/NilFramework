/* Protocol models only: no SDK, timing, MMIO or physical device access. */
#include <stdint.h>
#include "../../framework/native/nilframework_devices.h"
static int mode, seed, fault, opened, pointer, failed;
static uint8_t eeprom[4096], registers[256];
static int32_t trace[512]; static int trace_count;
static void emit(int value) { if (trace_count<512) trace[trace_count++]=value; else failed=1; }
void device_simulator_reset(void) { mode=0; opened=0; pointer=0; failed=0; trace_count=0; }
int device_simulator_finish(void) { return opened || failed ? -1 : 0; }
void model_configure(int kind,int value,int error)
{
    mode=kind; seed=value; fault=error;
    for (int i=0;i<4096;++i) eeprom[i]=(uint8_t)(i^(uint32_t)seed);
    for (int i=0;i<256;++i) registers[i]=(uint8_t)seed;
}
int model_count(void) { return trace_count; }
int model_trace(int i) { return i>=0 && i<trace_count ? trace[i] : -1; }
static int bad(void) { failed=1; return -1; }
int32_t hex_i2c_open(int32_t bus,int32_t address,int32_t speed)
{
    if (opened || bus!=0 || speed!=0 || (mode==1 ? address!=0x50 : mode!=2 || address!=0x26)) return bad();
    opened=1; emit(1); emit(bus); emit(address); emit(speed); return 1;
}
int32_t hex_i2c_close(int32_t handle) { if (!opened || handle!=1) return bad(); opened=0; emit(2); return 0; }
int32_t hex_i2c_transfer(int32_t handle,const uint8_t *write,int32_t wo,int32_t wc,uint8_t *read,int32_t ro,int32_t rc,int32_t operation,int32_t *transferred)
{
    if (!opened || handle!=1 || !transferred || wc<0 || rc<0 || wc>64 || rc>64 || wo<0 || ro<0 || operation<0 || operation>2) return bad();
    emit(3); emit(operation); emit(wc); emit(rc);
    for (int i=0;i<wc;++i) emit(write[wo+i]);
    if (fault) {
        if (rc) return bad();
        *transferred=fault==1 ? 0 : 1; int status=fault==1 ? 4 : 3;
        emit(status); emit(*transferred); return status;
    }
    if (mode==1) {
        if (wc) {
            if (wc<2) return bad();
            pointer=((int)write[wo]<<8)|write[wo+1];
            if (pointer>=4096 || (wc>2 && wc-2>32-(pointer&31))) return bad();
            for (int i=2;i<wc;++i) { eeprom[pointer]=write[wo+i]; pointer=(pointer+1)&4095; }
        }
        for (int i=0;i<rc;++i) { read[ro+i]=eeprom[pointer]; pointer=(pointer+1)&4095; }
    } else if (mode==2) {
        if (wc>2 || rc>1) return bad();
        if (wc) { pointer=write[wo]; if (wc==2) registers[pointer]=write[wo+1]; }
        if (rc) read[ro]=registers[pointer];
    } else return bad();
    for (int i=0;i<rc;++i) emit(read[ro+i]);
    *transferred=wc+rc; emit(1); emit(*transferred); return 1;
}
int32_t hex_spi_open(int32_t bus,int32_t cs,int32_t clock,int32_t spi_mode,int32_t flow,int32_t bits,int32_t active,int32_t configuration)
{
    if (mode!=3 || opened || bus!=0 || cs!=17 || clock!=500000 || spi_mode!=0 || flow!=0 || bits!=8 || active!=0 || configuration!=0) return bad();
    opened=1; emit(4); emit(bus); emit(cs); emit(clock); emit(spi_mode); emit(flow); emit(bits); emit(active); emit(configuration); return 1;
}
int32_t hex_spi_close(int32_t handle) { if (handle!=1) return bad(); if (!opened) return bad(); opened=0; emit(5); return 0; }
int32_t hex_spi_transfer(int32_t handle,const void *write,int32_t wo,int32_t wc,void *read,int32_t ro,int32_t rc,int32_t operation,int32_t bits)
{
    const uint8_t *tx=(const uint8_t *)write+wo; uint8_t *rx=(uint8_t *)read+ro;
    if (!opened || handle!=1 || mode!=3 || operation!=2 || bits!=8 || wc!=3 || rc!=3 || tx[0]!=1 || !(tx[1]&0x80) || (tx[1]&15) || tx[2]) return bad();
    emit(6); emit(operation); emit(bits); emit(wc); emit(rc);
    for (int i=0;i<wc;++i) emit(tx[i]);
    uint32_t value=((uint32_t)seed+((tx[1]>>4)&7)*137u)&1023u;
    rx[0]=0xa5; rx[1]=(uint8_t)(0xf8u|(value>>8)|(fault ? 4u : 0u)); rx[2]=(uint8_t)value;
    for (int i=0;i<rc;++i) emit(rx[i]);
    return 0;
}
