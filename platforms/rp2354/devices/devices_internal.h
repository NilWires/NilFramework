#ifndef HEX_RP_DEVICES_INTERNAL_H
#define HEX_RP_DEVICES_INTERNAL_H
#include "nilframework_rp2354_devices.h"
typedef struct HexRpAsyncDevice
{
    int32_t bus, address, clock, mode, flow, active, configuration;
    uint32_t timeout_us;
} HexRpAsyncDevice;
int32_t hex_rp_async_device(int32_t handle, int kind, HexRpAsyncDevice *device);
int32_t hex_rp_async_begin(int32_t handle, int kind, int bits);
void hex_rp_async_end(const HexRpAsyncDevice *device, int kind, int bits, bool reset);
#endif
