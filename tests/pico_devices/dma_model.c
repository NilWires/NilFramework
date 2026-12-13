#include "dma_model.h"
#include "hardware/dma.h"
#include "hardware/spi.h"
#include "hardware/i2c.h"
#include "hardware/regs/i2c.h"
#include "nilframework_pico_spi_io.h"
#include "nilframework_pico_async_io.h"
#include <stddef.h>

enum
{
    CHANNELS = 16,
    LOG = 512
};
typedef struct Channel
{
    bool claimed, busy, error;
    dma_channel_config config;
    volatile uint16_t *dst;
    const volatile uint16_t *src;
    uint count;
} Channel;
typedef struct Wire
{
    uint16_t commands[LOG], rx[16];
    uint count, read_index, head, available;
    uint32_t events, source;
    bool active;
} Wire;
static Channel channels[CHANNELS];
static Wire buses[2];
static uint16_t spi_ports[2], i2c_ports[2];
static int fault, limit = CHANNELS, abort_after = -1;
static uint32_t abort_source;
static bool paused, hold_stop, error_on_completion;

void pico_dma_reset(void)
{
    if (pico_dma_claimed()) fault = 1;
    for (int i = 0; i < CHANNELS; i++) channels[i] = (Channel){0};
    for (int i = 0; i < 2; i++) buses[i] = (Wire){0};
    paused = hold_stop = error_on_completion = false;
    limit = CHANNELS;
    abort_after = -1;
    abort_source = 0;
}
int pico_dma_claimed(void)
{
    int count = 0;
    for (int i = 0; i < CHANNELS; i++) count += channels[i].claimed;
    return count;
}
int pico_dma_fault(void) { return fault; }
void pico_dma_pause(bool value) { paused = value; }
void pico_dma_limit(int value) { limit = value; }
void pico_dma_inject_error(void)
{
    for (int i = 0; i < CHANNELS; i++)
        if (channels[i].claimed) channels[i].error = true;
}
void pico_dma_error_on_completion(bool value) { error_on_completion = value; }
void pico_i2c_fault(int after, uint32_t source)
{
    abort_after = after;
    abort_source = source;
}
void pico_i2c_hold_stop(bool value) { hold_stop = value; }
uint32_t pico_i2c_commands(int bus) { return buses[bus].count; }
uint16_t pico_i2c_command(int bus, uint32_t index)
{
    return index < buses[bus].count ? buses[bus].commands[index] : 0xffff;
}
int dma_claim_unused_channel(bool required)
{
    if (required) fault = 2;
    for (int i = 0; i < limit; i++)
        if (!channels[i].claimed)
        {
            channels[i].claimed = true;
            return i;
        }
    return -1;
}
void dma_channel_unclaim(uint c)
{
    if (!channels[c].claimed || channels[c].busy) fault = 3;
    channels[c].claimed = false;
}
void dma_channel_cleanup(uint c)
{
    if (!channels[c].claimed) fault = 4;
    channels[c].busy = false;
}
dma_channel_config dma_channel_get_default_config(uint c)
{
    (void)c;
    return (dma_channel_config){0};
}
void channel_config_set_transfer_data_size(dma_channel_config *c, uint size) { c->size = size; }
void channel_config_set_read_increment(dma_channel_config *c, bool value) { c->read_increment = value; }
void channel_config_set_write_increment(dma_channel_config *c, bool value) { c->write_increment = value; }
void channel_config_set_dreq(dma_channel_config *c, uint dreq) { c->dreq = dreq; }
void dma_channel_configure(uint c, const dma_channel_config *config, volatile void *dst,
                           const volatile void *src, uint count, bool trigger)
{
    Channel *d = &channels[c];
    if (!d->claimed || d->busy || config->size != DMA_SIZE_16 || !count || count > 64 || trigger) fault = 5;
    d->config = *config;
    d->dst = dst;
    d->src = src;
    d->count = count;
}
void dma_start_channel_mask(uint32_t mask)
{
    for (uint i = 0; i < CHANNELS; i++)
        if ((mask >> i) & 1u)
        {
            if (!channels[i].claimed || !channels[i].count) fault = 6;
            channels[i].busy = true;
        }
}
uint spi_get_dreq(spi_inst_t *s, bool tx) { return 100u + (uint)s->bus * 2 + (tx ? 1u : 0u); }
uint i2c_get_dreq(i2c_inst_t *s, bool tx) { return 200u + (uint)s->bus * 2 + (tx ? 1u : 0u); }
volatile void *hex_pico_spi_fifo(spi_inst_t *s) { return &spi_ports[s->bus]; }
volatile void *hex_pico_i2c_fifo(i2c_inst_t *s) { return &i2c_ports[s->bus]; }
void hex_pico_i2c_prepare(i2c_inst_t *s, uint32_t address)
{
    if (address < 8 || address > 0x77) fault = 7;
    buses[s->bus] = (Wire){0};
    s->restart_on_next = false;
}
uint32_t hex_pico_i2c_events(i2c_inst_t *s) { return buses[s->bus].events; }
uint32_t hex_pico_i2c_abort(i2c_inst_t *s) { return buses[s->bus].source; }
bool hex_pico_i2c_active(i2c_inst_t *s) { return buses[s->bus].active; }
bool hex_pico_dma_error(uint c) { return channels[c].error; }
void hex_pico_dma_clear_errors(uint c) { channels[c].error = false; }

static void step(void)
{
    if (paused) return;
    for (uint i = 0; i < CHANNELS; i++)
    {
        Channel *d = &channels[i];
        if (!d->busy || d->error) continue;
        bool tx = (d->config.dreq & 1u) != 0;
        uint16_t value = 0;
        if (d->config.read_increment != tx || d->config.write_increment == tx)
        {
            fault = 8;
            continue;
        }
        if (d->config.dreq < 200)
        {
            int bus = (int)(d->config.dreq - 100) / 2;
            spi_inst_t *s = bus ? spi1 : spi0;
            if (tx)
            {
                if (!spi_is_writable(s)) continue;
                value = *d->src;
                hex_pico_spi_put(s, value);
            }
            else
            {
                if (!spi_is_readable(s)) continue;
                value = hex_pico_spi_get(s);
                *d->dst = value;
            }
        }
        else
        {
            int bus = (int)(d->config.dreq - 200) / 2;
            Wire *w = &buses[bus];
            if (w->events & I2C_IC_RAW_INTR_STAT_TX_ABRT_BITS) continue;
            if (tx)
            {
                if (abort_after >= 0 && w->count >= (uint)abort_after)
                {
                    w->source = abort_source;
                    w->events |= I2C_IC_RAW_INTR_STAT_TX_ABRT_BITS;
                    continue;
                }
                value = *d->src;
                bool read = (value & I2C_IC_DATA_CMD_CMD_BITS) != 0;
                if (read && w->available == 16) continue;
                if (w->count == LOG)
                {
                    fault = 9;
                    continue;
                }
                w->commands[w->count++] = value;
                w->active = true;
                if (read)
                {
                    w->rx[(w->head + w->available) % 16] = (uint16_t)(uint8_t)(0x40 + w->read_index++);
                    w->available++;
                }
                if ((value & I2C_IC_DATA_CMD_STOP_BITS) && !hold_stop)
                {
                    w->events |= I2C_IC_RAW_INTR_STAT_STOP_DET_BITS;
                    w->active = false;
                }
            }
            else
            {
                if (!w->available) continue;
                *d->dst = w->rx[w->head];
                w->head = (w->head + 1) % 16;
                w->available--;
            }
        }
        if (d->config.read_increment) d->src++;
        if (d->config.write_increment) d->dst++;
        if (!--d->count)
        {
            d->busy = false;
            if (error_on_completion) d->error = true;
        }
    }
}
bool dma_channel_is_busy(uint c)
{
    step();
    return channels[c].busy;
}
