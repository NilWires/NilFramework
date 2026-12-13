#ifndef NILFRAMEWORK_RP2354_DEVICES_H
#define NILFRAMEWORK_RP2354_DEVICES_H
/* Including this backend-specific header selects RP2354 for legacy standalone tests. */
#if !defined(NILFRAMEWORK_RP2354) && !defined(NILFRAMEWORK_ESP32) && !defined(NILFRAMEWORK_STM32)
#define NILFRAMEWORK_RP2354 1
#endif
#include "nilframework_platform.h"
#if !defined(NILFRAMEWORK_RP2354)
#error RP2354 adapter cannot be compiled for another platform
#endif
#include <stdbool.h>
#include <stdint.h>
#include "nilframework_devices.h"
#ifdef __cplusplus
extern "C"
{
#endif
    enum
    {
        HEX_RP_NOT_CONFIGURED = -1,
        HEX_RP_ARGUMENT = -2,
        HEX_RP_BUSY = -3,
        HEX_RP_HANDLE = -4,
        HEX_RP_CONTEXT = -5,
        HEX_RP_UNSUPPORTED = -6,
        HEX_RP_TIMEOUT = -7,
        HEX_RP_IO = -8,
        HEX_RP_LIMIT = -9,
        HEX_RP_CANCELLED = -10,
        HEX_RP_SPI_DUPLICATE = -12
    };
    typedef struct HexRpSpiPins
    {
        int32_t sck, tx, rx;
    } HexRpSpiPins;
    typedef struct HexRpI2cPins
    {
        int32_t sda, scl;
        bool internal_pullups;
    } HexRpI2cPins;
    typedef struct HexRpDevicesConfig
    {
        /* Only exposed, application-owned pads. Exclude flash, debug and SDK users.
         * SDK PICO_RP2350A selects 30 pads; B selects 48. No default pin assignment. */
        uint64_t allowed_pins;
        HexRpSpiPins spi[2]; /* {-1,-1,-1} disables bus; rx=-1 permits simplex TX. */
        HexRpI2cPins i2c[2]; /* {-1,-1,false} disables bus. External pullups preferred. */
        uint32_t spi_timeout_us, i2c_timeout_us;
    } HexRpDevicesConfig;
    /* Core 0 thread mode only, single execution context, no IRQ/RTOS reentry.
     * Init validates/copies configuration without touching GPIO or peripherals.
     * Reconfiguration/deinit is refused while any adapter resource is open.
     * No SDK client may access an adapter-owned bus/pin directly. */
    int32_t hex_rp2354_devices_init(const HexRpDevicesConfig *config);
    int32_t hex_rp2354_devices_deinit(void);
#ifdef __cplusplus
}
#endif
#endif
