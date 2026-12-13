#include "nilframework_rp2354_async.h"
#include "devices_internal.h"
#include "hardware/dma.h"
#include "hardware/sync.h"
#include "hardware/gpio.h"
#include "hardware/spi.h"
#include "hardware/i2c.h"
#include "hardware/regs/i2c.h"
#include "pico/time.h"
#include "pico.h"
#include "nilframework_pico_spi_io.h"
#include "nilframework_pico_async_io.h"
#include <limits.h>
#include <stddef.h>

enum
{
    SLOTS = 4,
    CHUNK = 64
};
typedef struct Async
{
    int32_t ticket, kind, bits, operation, wc, rc;
    HexRpAsyncDevice device;
    HexRpAsyncResult result;
    const void *write;
    void *read;
    uint32_t position, length, chunk, chunk_reads, read_position;
    int tx_dma, rx_dma;
    absolute_time_t deadline;
    uint16_t tx[CHUNK], rx[CHUNK];
} Async;
static Async slots[SLOTS];
static uint32_t next_ticket = 1;
static int context(void)
{
    return get_core_num() == 0 && __get_current_exception() == 0 ? 0 : HEX_RP_CONTEXT;
}
static spi_inst_t *spi(Async *a) { return a->device.bus ? spi1 : spi0; }
static i2c_inst_t *i2c(Async *a) { return a->device.bus ? i2c1 : i2c0; }
static Async *find(int32_t ticket)
{
    for (int i = 0; i < SLOTS; i++)
        if (ticket > 0 && slots[i].ticket == ticket) return &slots[i];
    return NULL;
}
static bool slice(const void *pointer, int32_t offset, int32_t count, unsigned width, uintptr_t *out)
{
    if (offset < 0 || count < 0 || (!pointer && count) || (uintptr_t)pointer % width) return false;
    uint64_t start = (uint64_t)(uint32_t)offset * width, bytes = (uint64_t)(uint32_t)count * width;
    if (start > UINTPTR_MAX - (uintptr_t)pointer ||
        bytes > UINTPTR_MAX - ((uintptr_t)pointer + (uintptr_t)start))
        return false;
    *out = (uintptr_t)pointer + (uintptr_t)start;
    return true;
}
static uint16_t reverse(uint16_t v, int bits)
{
    uint16_t r = 0;
    for (int i = 0; i < bits; i++)
    {
        r = (uint16_t)((r << 1) | (v & 1u));
        v >>= 1;
    }
    return r;
}
static void dma_free(Async *a)
{
    /* SDK cleanup disables EN/chain before abort (RP2350-E5), masks/clears
     * only these channels' IRQs and retires in-flight writes before reuse. */
    if (a->tx_dma >= 0)
    {
        dma_channel_cleanup((uint)a->tx_dma);
        dma_channel_unclaim((uint)a->tx_dma);
        a->tx_dma = -1;
    }
    if (a->rx_dma >= 0)
    {
        dma_channel_cleanup((uint)a->rx_dma);
        dma_channel_unclaim((uint)a->rx_dma);
        a->rx_dma = -1;
    }
    __dmb();
}
static void finish(Async *a, int state, int result)
{
    dma_free(a);
    hex_rp_async_end(&a->device, a->kind, a->bits, state != HEX_ASYNC_COMPLETED);
    a->result.state = state;
    a->result.result = result;
}
static void configure_dma(int channel, volatile void *dst, const volatile void *src, uint count, bool tx,
                          uint dreq)
{
    dma_channel_config c = dma_channel_get_default_config((uint)channel);
    channel_config_set_transfer_data_size(&c, DMA_SIZE_16);
    channel_config_set_read_increment(&c, tx);
    channel_config_set_write_increment(&c, !tx);
    channel_config_set_dreq(&c, dreq);
    hex_pico_dma_clear_errors((uint)channel);
    dma_channel_configure((uint)channel, &c, dst, src, count, false);
}
static void launch(Async *a)
{
    uint32_t remaining = a->length - a->position;
    a->chunk = remaining < CHUNK ? remaining : CHUNK;
    a->chunk_reads = 0;
    for (uint32_t i = 0; i < a->chunk; i++)
    {
        uint32_t p = a->position + i;
        if (a->kind == 1)
        {
            uint16_t v = a->operation == 1 ? 0
                         : a->bits == 8    ? ((const uint8_t *)a->write)[p]
                                           : ((const uint16_t *)a->write)[p];
            a->tx[i] = a->device.flow ? reverse(v, a->bits) : v;
        }
        else
        {
            uint16_t cmd = p < (uint32_t)a->wc ? ((const uint8_t *)a->write)[p] : I2C_IC_DATA_CMD_CMD_BITS;
            if (p == (uint32_t)a->wc && a->wc && a->rc) cmd |= I2C_IC_DATA_CMD_RESTART_BITS;
            if (p == a->length - 1) cmd |= I2C_IC_DATA_CMD_STOP_BITS;
            a->tx[i] = cmd;
            if (p >= (uint32_t)a->wc) a->chunk_reads++;
        }
    }
    uint rx_count = a->kind == 1 ? a->chunk : a->chunk_reads;
    volatile void *fifo = a->kind == 1 ? hex_pico_spi_fifo(spi(a)) : hex_pico_i2c_fifo(i2c(a));
    uint tx_dreq = a->kind == 1 ? spi_get_dreq(spi(a), true) : i2c_get_dreq(i2c(a), true);
    uint rx_dreq = a->kind == 1 ? spi_get_dreq(spi(a), false) : i2c_get_dreq(i2c(a), false);
    if (rx_count) configure_dma(a->rx_dma, a->rx, fifo, rx_count, false, rx_dreq);
    configure_dma(a->tx_dma, fifo, a->tx, a->chunk, true, tx_dreq);
    __dmb();
    dma_start_channel_mask((1u << a->tx_dma) | (rx_count ? 1u << a->rx_dma : 0));
}
static int32_t start(int32_t handle, int kind, const void *write, int32_t wo, int32_t wc, void *read,
                     int32_t ro, int32_t rc, int op, int bits)
{
    int error = context();
    if (error) return error;
    uintptr_t tx, rx;
    unsigned width = bits == 16 ? 2u : 1u;
    if (op < 0 || op > 2 || (bits != 8 && bits != 16) || !slice(write, wo, wc, width, &tx) ||
        !slice(read, ro, rc, width, &rx) || (op == 0 && rc) || (op == 1 && wc) ||
        (kind == 1 && op == 2 && wc != rc) || (kind == 2 && wc > INT32_MAX - rc))
        return HEX_RP_ARGUMENT;
    size_t wt = (size_t)wc * width, rt = (size_t)rc * width;
    if (kind == 1 && wt && rt && tx != rx && tx < rx + rt && rx < tx + wt) return HEX_RP_ARGUMENT;
    HexRpAsyncDevice device;
    error = hex_rp_async_device(handle, kind, &device);
    if (error) return error;
    if (kind == 1 && ((op == 2 && device.configuration != 0) || (op == 1 && device.configuration == 2)))
        return HEX_RP_UNSUPPORTED;
    Async *a = NULL;
    for (int i = 0; i < SLOTS; i++)
        if (!slots[i].ticket)
        {
            a = &slots[i];
            break;
        }
    if (!a || next_ticket > INT32_MAX) return HEX_RP_LIMIT;
    *a = (Async){0};
    a->tx_dma = a->rx_dma = -1;
    a->kind = kind;
    a->device = device;
    a->write = (const void *)tx;
    a->read = (void *)rx;
    a->wc = wc;
    a->rc = rc;
    a->operation = op;
    a->bits = bits;
    a->length = kind == 1 ? (uint32_t)(wc ? wc : rc) : (uint32_t)(wc + rc);
    if (a->length)
    {
        a->tx_dma = dma_claim_unused_channel(false);
        if (a->tx_dma < 0) return HEX_RP_BUSY;
        a->rx_dma = dma_claim_unused_channel(false);
        if (a->rx_dma < 0)
        {
            dma_free(a);
            return HEX_RP_BUSY;
        }
        dma_channel_cleanup((uint)a->tx_dma);
        dma_channel_cleanup((uint)a->rx_dma);
        hex_pico_dma_clear_errors((uint)a->tx_dma);
        hex_pico_dma_clear_errors((uint)a->rx_dma);
        error = hex_rp_async_begin(handle, kind, bits);
        if (error)
        {
            dma_free(a);
            return error;
        }
        a->deadline = make_timeout_time_us(device.timeout_us);
        if (kind == 1)
        {
            /* Bounded FIFO cleanup; no blocking transfer loop in Start. */
            for (int i = 0; i < 8 && spi_is_readable(spi(a)); i++) (void)hex_pico_spi_get(spi(a));
            if (spi_is_readable(spi(a)))
            {
                dma_free(a);
                hex_rp_async_end(&device, kind, bits, true);
                return HEX_RP_IO;
            }
            if (device.address >= 0) gpio_put((uint)device.address, device.active);
        }
        else
            hex_pico_i2c_prepare(i2c(a), (uint32_t)device.address);
        launch(a);
    }
    else
        a->result = (HexRpAsyncResult){HEX_ASYNC_COMPLETED, kind == 1 ? 0 : 1, 0};
    a->ticket = (int32_t)next_ticket++;
    return a->ticket;
}
int32_t hex_rp2354_spi_start(int32_t h, const void *w, int32_t wo, int32_t wc, void *r, int32_t ro,
                             int32_t rc, int32_t op, int32_t bits)
{
    return start(h, 1, w, wo, wc, r, ro, rc, op, bits);
}
int32_t hex_rp2354_i2c_start(int32_t h, const uint8_t *w, int32_t wo, int32_t wc, uint8_t *r, int32_t ro,
                             int32_t rc, int32_t op)
{
    return start(h, 2, w, wo, wc, r, ro, rc, op, 8);
}
int32_t hex_rp2354_async_poll(int32_t ticket, HexRpAsyncResult *out)
{
    int error = context();
    if (error) return error;
    if (!out) return HEX_RP_ARGUMENT;
    Async *a = find(ticket);
    if (!a) return HEX_RP_HANDLE;
    if (a->result.state == HEX_ASYNC_PENDING)
    {
        uint32_t events = a->kind == 2 ? hex_pico_i2c_events(i2c(a)) : 0;
        if (events & I2C_IC_RAW_INTR_STAT_TX_ABRT_BITS)
        {
            uint32_t source = hex_pico_i2c_abort(i2c(a));
            int status = (source & (I2C_IC_TX_ABRT_SOURCE_ABRT_7B_ADDR_NOACK_BITS |
                                    I2C_IC_TX_ABRT_SOURCE_ABRT_TXDATA_NOACK_BITS))
                             ? 4
                             : 0;
            finish(a, HEX_ASYNC_FAILED, status);
        }
        else if (hex_pico_dma_error((uint)a->tx_dma) || hex_pico_dma_error((uint)a->rx_dma))
            finish(a, HEX_ASYNC_FAILED, HEX_RP_IO);
        /* Completion is evidence from the hardware; the deadline only bounds
         * work that is still outstanding. Checking the deadline first would
         * report a finished transfer as a timeout when the owner polls late. */
        else if (!dma_channel_is_busy((uint)a->tx_dma) &&
                 (!(a->kind == 1 || a->chunk_reads) || !dma_channel_is_busy((uint)a->rx_dma)))
        {
            __dmb();
            /* Hardware can finish/fail between the first status read and BUSY
             * becoming false. Never commit a chunk or clear DMA errors until
             * checking the now-idle channels and controller again. */
            events = a->kind == 2 ? hex_pico_i2c_events(i2c(a)) : 0;
            if (events & I2C_IC_RAW_INTR_STAT_TX_ABRT_BITS)
            {
                uint32_t source = hex_pico_i2c_abort(i2c(a));
                int status = (source & (I2C_IC_TX_ABRT_SOURCE_ABRT_7B_ADDR_NOACK_BITS |
                                        I2C_IC_TX_ABRT_SOURCE_ABRT_TXDATA_NOACK_BITS))
                                 ? 4
                                 : 0;
                finish(a, HEX_ASYNC_FAILED, status);
                *out = a->result;
                return 0;
            }
            if (hex_pico_dma_error((uint)a->tx_dma) || hex_pico_dma_error((uint)a->rx_dma))
            {
                finish(a, HEX_ASYNC_FAILED, HEX_RP_IO);
                *out = a->result;
                return 0;
            }
            if (a->chunk)
            {
                if (a->kind == 1 && a->operation != 0)
                    for (uint32_t i = 0; i < a->chunk; i++)
                    {
                        uint16_t v = a->device.flow ? reverse(a->rx[i], a->bits) : a->rx[i];
                        if (a->bits == 8)
                            ((uint8_t *)a->read)[a->position + i] = (uint8_t)v;
                        else
                            ((uint16_t *)a->read)[a->position + i] = v;
                    }
                if (a->kind == 2)
                    for (uint32_t i = 0; i < a->chunk_reads; i++)
                        ((uint8_t *)a->read)[a->read_position++] = (uint8_t)a->rx[i];
                a->position += a->chunk;
                a->chunk = 0;
                a->result.transferred = a->kind == 1       ? (int32_t)a->position
                                        : a->read_position ? a->wc + (int32_t)a->read_position
                                                           : 0;
            }
            if (a->position < a->length)
            {
                if (events & I2C_IC_RAW_INTR_STAT_STOP_DET_BITS)
                    finish(a, HEX_ASYNC_FAILED, 0);
                else if (time_reached(a->deadline))
                    finish(a, HEX_ASYNC_FAILED, a->kind == 1 ? HEX_RP_TIMEOUT : 2);
                else
                    launch(a);
            }
            else if (a->kind == 1
                         ? !spi_is_busy(spi(a))
                         : ((events & I2C_IC_RAW_INTR_STAT_STOP_DET_BITS) && !hex_pico_i2c_active(i2c(a))))
            {
                a->result.transferred = (int32_t)a->length;
                finish(a, HEX_ASYNC_COMPLETED, a->kind == 1 ? 0 : 1);
            }
            else if (time_reached(a->deadline))
                finish(a, HEX_ASYNC_FAILED, a->kind == 1 ? HEX_RP_TIMEOUT : 2);
        }
        else if (time_reached(a->deadline))
            finish(a, HEX_ASYNC_FAILED, a->kind == 1 ? HEX_RP_TIMEOUT : 2);
    }
    *out = a->result;
    return 0;
}
int32_t hex_rp2354_async_cancel(int32_t ticket)
{
    int error = context();
    if (error) return error;
    Async *a = find(ticket);
    if (!a) return HEX_RP_HANDLE;
    if (a->result.state == HEX_ASYNC_PENDING) finish(a, HEX_ASYNC_CANCELLED, HEX_RP_CANCELLED);
    return 0;
}
int32_t hex_rp2354_async_release(int32_t ticket)
{
    int error = context();
    if (error) return error;
    Async *a = find(ticket);
    if (!a) return HEX_RP_HANDLE;
    if (a->result.state == HEX_ASYNC_PENDING) return HEX_RP_BUSY;
    a->ticket = 0;
    return 0;
}
