#include "nilframework_rp2354_async_managed.h"
#include "pico.h"
#include <stddef.h>
enum
{
    MANAGED_SLOTS = 4
};
typedef struct ManagedOperation
{
    int32_t ticket;
    HaBuffer write, read;
} ManagedOperation;
static ManagedOperation operations[MANAGED_SLOTS];
static HaContext *context;
static int execution(void)
{
    return get_core_num() == 0 && __get_current_exception() == 0 ? 0 : HEX_RP_CONTEXT;
}
static bool occupied(void)
{
    for (int i = 0; i < MANAGED_SLOTS; i++)
        if (operations[i].ticket) return true;
    return false;
}
int32_t hex_rp2354_async_bind(HaContext *value)
{
    int error = execution();
    if (error) return error;
    if (occupied()) return HEX_RP_BUSY;
    if (!value || !value->first) return HEX_RP_ARGUMENT;
    context = value;
    return 0;
}
int32_t hex_rp2354_async_unbind(void)
{
    int error = execution();
    if (error) return error;
    if (occupied()) return HEX_RP_BUSY;
    context = NULL;
    return 0;
}
static ManagedOperation *find(int32_t ticket)
{
    for (int i = 0; i < MANAGED_SLOTS; i++)
        if (ticket > 0 && operations[i].ticket == ticket) return &operations[i];
    return NULL;
}
static void release_buffers(ManagedOperation *op)
{
    if (op->read.handle.owner) (void)ha_buffer_release(context, &op->read);
    if (op->write.handle.owner) (void)ha_buffer_release(context, &op->write);
}
static int32_t start(int32_t h, int kind, const void *w, int32_t wo, int32_t wc, void *r, int32_t ro,
                     int32_t rc, int32_t operation, int32_t bits)
{
    int error = execution();
    if (error) return error;
    if (!context) return HEX_RP_NOT_CONFIGURED;
    if (wc < 0 || rc < 0 || wo < 0 || ro < 0 || (wc && !w) || (rc && !r) || (bits != 8 && bits != 16))
        return HEX_RP_ARGUMENT;
    ManagedOperation *op = NULL;
    for (int i = 0; i < MANAGED_SLOTS; i++)
        if (!operations[i].ticket)
        {
            op = &operations[i];
            break;
        }
    if (!op) return HEX_RP_LIMIT;
    /* These entry points accept only base data pointers produced by managed
     * byte[]/ushort[] import marshaling. Offsets are passed separately.
     * HaBuffer verifies ownership, value-array width and slice bounds. */
    if (wc &&
        ha_buffer_acquire(context, &op->write, (HaSequence *)w - 1, wo, wc, (uint32_t)bits / 8) != HA_OK)
        return HEX_RP_ARGUMENT;
    if (rc && ha_buffer_acquire(context, &op->read, (HaSequence *)r - 1, ro, rc, (uint32_t)bits / 8) != HA_OK)
    {
        release_buffers(op);
        return HEX_RP_ARGUMENT;
    }
    int32_t ticket = kind == 1 ? hex_rp2354_spi_start(h, w, wo, wc, r, ro, rc, operation, bits)
                               : hex_rp2354_i2c_start(h, w, wo, wc, r, ro, rc, operation);
    if (ticket < 0)
    {
        release_buffers(op);
        return ticket;
    }
    op->ticket = ticket;
    return ticket;
}
int32_t hex_managed_spi_start(int32_t h, const void *w, int32_t wo, int32_t wc, void *r, int32_t ro,
                              int32_t rc, int32_t operation, int32_t bits)
{
    return start(h, 1, w, wo, wc, r, ro, rc, operation, bits);
}
int32_t hex_managed_i2c_start(int32_t h, const uint8_t *w, int32_t wo, int32_t wc, uint8_t *r, int32_t ro,
                              int32_t rc, int32_t operation)
{
    return start(h, 2, w, wo, wc, r, ro, rc, operation, 8);
}
int32_t hex_managed_async_poll(int32_t ticket, int32_t *state, int32_t *result, int32_t *transferred)
{
    int error = execution();
    if (error) return error;
    if (!state || !result || !transferred) return HEX_RP_ARGUMENT;
    if (!find(ticket)) return HEX_RP_HANDLE;
    HexRpAsyncResult value;
    error = hex_rp2354_async_poll(ticket, &value);
    if (error) return error;
    *state = value.state;
    *result = value.result;
    *transferred = value.transferred;
    return 0;
}
int32_t hex_managed_async_cancel(int32_t ticket)
{
    int error = execution();
    if (error) return error;
    if (!find(ticket)) return HEX_RP_HANDLE;
    return hex_rp2354_async_cancel(ticket);
}
int32_t hex_managed_async_release(int32_t ticket)
{
    int error = execution();
    if (error) return error;
    ManagedOperation *op = find(ticket);
    if (!op) return HEX_RP_HANDLE;
    error = hex_rp2354_async_release(ticket);
    if (error) return error;
    release_buffers(op);
    op->ticket = 0;
    return 0;
}
