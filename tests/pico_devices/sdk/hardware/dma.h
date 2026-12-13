#ifndef MOCK_DMA_H
#define MOCK_DMA_H
#include "pico/platform.h"
enum
{
    DMA_SIZE_16 = 1
};
typedef struct dma_channel_config
{
    uint size, dreq;
    bool read_increment, write_increment;
} dma_channel_config;
int dma_claim_unused_channel(bool required);
void dma_channel_unclaim(uint channel);
void dma_channel_cleanup(uint channel);
dma_channel_config dma_channel_get_default_config(uint channel);
void channel_config_set_transfer_data_size(dma_channel_config *, uint);
void channel_config_set_read_increment(dma_channel_config *, bool);
void channel_config_set_write_increment(dma_channel_config *, bool);
void channel_config_set_dreq(dma_channel_config *, uint);
void dma_channel_configure(uint, const dma_channel_config *, volatile void *, const volatile void *, uint,
                           bool);
void dma_start_channel_mask(uint32_t);
bool dma_channel_is_busy(uint);
#endif
