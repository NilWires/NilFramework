#ifndef NILFRAMEWORK_RP2354_ASYNC_H
#define NILFRAMEWORK_RP2354_ASYNC_H
#include "nilframework_rp2354_devices.h"
#ifdef __cplusplus
extern "C"
{
#endif
    enum
    {
        HEX_ASYNC_PENDING = 0,
        HEX_ASYNC_COMPLETED = 1,
        HEX_ASYNC_FAILED = 2,
        HEX_ASYNC_CANCELLED = 3
    };
    typedef struct HexRpAsyncResult
    {
        int32_t state, result, transferred; /* elements for SPI, bytes for I2C */
    } HexRpAsyncResult;
    /* Start returns a positive ticket or a negative adapter error. Native buffers
     * must remain alive, accessible and unchanged until terminal poll/cancel.
     * No allocation, callbacks, IRQ handlers or implicit worker; call poll regularly.
     * 4 retained tickets, one active operation per bus. Release every ticket.
     * DMA uses bounded internal staging; native pointers must address valid CPU RAM.
     * Poll returns 0 when the result was read, including pending and failed results. */
    int32_t hex_rp2354_spi_start(int32_t handle, const void *write, int32_t wo, int32_t wc, void *read,
                                 int32_t ro, int32_t rc, int32_t operation, int32_t bits);
    int32_t hex_rp2354_i2c_start(int32_t handle, const uint8_t *write, int32_t wo, int32_t wc, uint8_t *read,
                                 int32_t ro, int32_t rc, int32_t operation);
    int32_t hex_rp2354_async_poll(int32_t ticket, HexRpAsyncResult *result);
    int32_t hex_rp2354_async_cancel(int32_t ticket);
    int32_t hex_rp2354_async_release(int32_t ticket);
#ifdef __cplusplus
}
#endif
#endif
