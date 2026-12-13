#ifndef HEX_PICO_ASYNC_IO_H
#define HEX_PICO_ASYNC_IO_H
#include "hardware/dma.h"
#include "hardware/spi.h"
#include "hardware/i2c.h"
static inline volatile void *hex_pico_spi_fifo(spi_inst_t *spi) { return &spi_get_hw(spi)->dr; }
static inline volatile void *hex_pico_i2c_fifo(i2c_inst_t *i2c) { return &i2c_get_hw(i2c)->data_cmd; }
static inline void hex_pico_i2c_prepare(i2c_inst_t *i2c, uint32_t address)
{
    i2c_hw_t *hw = i2c_get_hw(i2c);
    hw->enable = 0;
    hw->tar = address;
    (void)hw->clr_intr;
    /* Pause SCL at a full RX FIFO instead of losing data if RX DMA is delayed. */
    hw->con |= I2C_IC_CON_RX_FIFO_FULL_HLD_CTRL_BITS;
    hw->dma_tdlr = 0;
    hw->dma_rdlr = 0;
    hw->dma_cr = 3;
    hw->enable = 1;
    i2c->restart_on_next = false;
}
static inline uint32_t hex_pico_i2c_events(i2c_inst_t *i2c) { return i2c_get_hw(i2c)->raw_intr_stat; }
static inline uint32_t hex_pico_i2c_abort(i2c_inst_t *i2c) { return i2c_get_hw(i2c)->tx_abrt_source; }
static inline bool hex_pico_i2c_active(i2c_inst_t *i2c)
{
    return (i2c_get_hw(i2c)->status & I2C_IC_STATUS_MST_ACTIVITY_BITS) != 0;
}
static inline bool hex_pico_dma_error(uint channel)
{
    return (dma_channel_hw_addr(channel)->ctrl_trig & DMA_CH0_CTRL_TRIG_AHB_ERROR_BITS) != 0;
}
static inline void hex_pico_dma_clear_errors(uint channel)
{
    dma_channel_hw_t *hw = dma_channel_hw_addr(channel);
    hw->al1_ctrl = (hw->al1_ctrl & ~DMA_CH0_CTRL_TRIG_EN_BITS) | DMA_CH0_CTRL_TRIG_READ_ERROR_BITS |
                   DMA_CH0_CTRL_TRIG_WRITE_ERROR_BITS;
}
#endif
