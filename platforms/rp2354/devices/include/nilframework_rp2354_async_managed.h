#ifndef HEX_RP_ASYNC_MANAGED_H
#define HEX_RP_ASYNC_MANAGED_H
#include "nilframework_runtime.h"
#include "nilframework_rp2354_async.h"
#ifdef __cplusplus
extern "C"
{
#endif
    /* Optional managed bridge, one HaContext, explicit startup/shutdown.
     * Bind after runtime/devices init. Unbind refuses outstanding operations.
     * Context must outlive every operation, even an unreachable managed wrapper. */
    int32_t hex_rp2354_async_bind(HaContext *context);
    int32_t hex_rp2354_async_unbind(void);
    int32_t hex_managed_spi_start(int32_t, const void *, int32_t, int32_t, void *, int32_t, int32_t, int32_t,
                                  int32_t);
    int32_t hex_managed_i2c_start(int32_t, const uint8_t *, int32_t, int32_t, uint8_t *, int32_t, int32_t,
                                  int32_t);
    int32_t hex_managed_async_poll(int32_t, int32_t *, int32_t *, int32_t *);
    int32_t hex_managed_async_cancel(int32_t);
    int32_t hex_managed_async_release(int32_t);
#ifdef __cplusplus
}
#endif
#endif
