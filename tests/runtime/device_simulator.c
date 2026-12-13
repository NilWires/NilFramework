/* Validation backend only. No SDK, MMIO or physical-device access. */
#include <stdint.h>
#include "../../framework/native/nilframework_devices.h"
static int32_t open_pins[32], values[32], modes[32];
typedef struct Device { int32_t token, kind, bus, address, configuration; } Device;
static Device devices[16]; static int32_t next_token;
static int claimed(int32_t pin) { if (open_pins[pin]) return 1; for (int i=0;i<16;i++) if (devices[i].token && devices[i].kind==1 && devices[i].address==pin) return 1; return 0; }
void device_simulator_reset(void) { for (int i=0;i<32;i++) { open_pins[i]=0; values[i]=0; modes[i]=0; } for (int i=0;i<16;i++) devices[i].token=0; next_token=1; }
int device_simulator_finish(void) { for (int i=0;i<32;i++) if (open_pins[i]) return -1; for (int i=0;i<16;i++) if (devices[i].token) return -2; return 0; }
int32_t hex_gpio_count(void) { return 32; }
int32_t hex_gpio_supported(int32_t pin,int32_t mode) { return pin>=0 && pin<32 && mode>=0 && mode<=3; }
int32_t hex_gpio_open(int32_t pin,int32_t mode) { if (!hex_gpio_supported(pin,mode) || claimed(pin)) return -1; open_pins[pin]=1; modes[pin]=mode; return 0; }
int32_t hex_gpio_close(int32_t pin) { if (pin<0 || pin>=32 || !open_pins[pin]) return -1; open_pins[pin]=0; return 0; }
int32_t hex_gpio_read(int32_t pin) { return pin>=0 && pin<32 && open_pins[pin] ? values[pin] : -1; }
int32_t hex_gpio_write(int32_t pin,int32_t value) { if (pin<0 || pin>=32 || !open_pins[pin]) return -1; values[pin]=value != 0; return 0; }
int32_t hex_gpio_mode(int32_t pin,int32_t mode) { if (!hex_gpio_supported(pin,mode) || !open_pins[pin]) return -1; modes[pin]=mode; return 0; }
int32_t native_bytes(uint8_t *data,int32_t length) { int32_t sum=0; for (int32_t i=0;i<length;i++) { sum+=data[i]; data[i]=(uint8_t)(data[i]+1); } return sum; }
static Device *find(int32_t token,int kind) { for (int i=0;i<16;i++) if (devices[i].token==token && devices[i].kind==kind) return &devices[i]; return 0; }
static int32_t acquire(int32_t kind,int32_t bus,int32_t address,int32_t configuration)
{
    for (int i=0;i<16;i++) if (devices[i].token && devices[i].kind==kind && devices[i].bus==bus && devices[i].address==address) return -1;
    for (int i=0;i<16;i++) if (!devices[i].token) { devices[i]=(Device){next_token++,kind,bus,address,configuration}; return devices[i].token; }
    return -1;
}
int32_t hex_spi_open(int32_t bus,int32_t cs,int32_t clock,int32_t mode,int32_t flow,int32_t bits,int32_t active,int32_t configuration)
{
    if (bus<0 || bus>1 || cs< -1 || cs>=32 || clock<=0 || mode<0 || mode>3 || flow<0 || flow>1 || (bits!=8 && bits!=16) || active<0 || active>1 || configuration<0 || configuration>2 || (cs>=0 && claimed(cs))) return -1;
    return acquire(1,bus,cs,configuration);
}
int32_t hex_spi_close(int32_t handle) { Device *device=find(handle,1); if (!device) return -1; device->token=0; return 0; }
int32_t hex_spi_transfer(int32_t handle,const void *write,int32_t wo,int32_t wc,void *read,int32_t ro,int32_t rc,int32_t operation,int32_t bits)
{
    Device *device=find(handle,1);
    if (!device || !write || !read || wo<0 || ro<0 || wc<0 || rc<0 || operation<0 || operation>2 || (bits!=8 && bits!=16)) return -1;
    if ((operation==2 && (device->configuration!=0 || wc!=rc)) || (operation==1 && device->configuration==2)) return -1;
    for (int32_t i=0;i<rc;i++) {
        if (bits==8) ((uint8_t *)read)[ro+i]=operation==2 ? (uint8_t)(((const uint8_t *)write)[wo+i]^0xa5u) : (uint8_t)(0x30+device->bus+i);
        else ((uint16_t *)read)[ro+i]=operation==2 ? (uint16_t)(((const uint16_t *)write)[wo+i]^0xa55au) : (uint16_t)(0x3030+device->bus+i);
    }
    return 0;
}
int32_t hex_i2c_open(int32_t bus,int32_t address,int32_t speed) { if (bus<0 || bus>1 || address<0 || address>127 || speed<0 || speed>2) return -1; return acquire(2,bus,address,0); }
int32_t hex_i2c_close(int32_t handle) { Device *device=find(handle,2); if (!device) return -1; device->token=0; return 0; }
int32_t hex_i2c_transfer(int32_t handle,const uint8_t *write,int32_t wo,int32_t wc,uint8_t *read,int32_t ro,int32_t rc,int32_t operation,int32_t *transferred)
{
    Device *device=find(handle,2); if (!transferred) return -1; *transferred=0;
    if (!device || !write || !read || wo<0 || ro<0 || wc<0 || rc<0 || wc>INT32_MAX-rc || operation<0 || operation>2) return -1;
    if (device->address==0x55) return 4;
    if (device->address==0x56) return 2;
    if (device->address==0x58) return 0;
    int32_t count=wc+rc, status=1;
    if (device->address==0x57 && count) { count--; status=3; }
    uint32_t sum=(uint32_t)device->address;
    for (int32_t i=0;i<wc && i<count;i++) sum+=write[wo+i];
    for (int32_t i=0;i<rc && wc+i<count;i++) read[ro+i]=(uint8_t)(sum+(uint32_t)i);
    *transferred=count; return status;
}
