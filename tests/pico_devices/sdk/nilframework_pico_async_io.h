#include "hardware/dma.h"
#include "hardware/spi.h"
#include "hardware/i2c.h"
volatile void *hex_pico_spi_fifo(spi_inst_t *);
volatile void *hex_pico_i2c_fifo(i2c_inst_t *);
void hex_pico_i2c_prepare(i2c_inst_t *, uint32_t);
uint32_t hex_pico_i2c_events(i2c_inst_t *);
uint32_t hex_pico_i2c_abort(i2c_inst_t *);
bool hex_pico_i2c_active(i2c_inst_t *);
bool hex_pico_dma_error(uint);
void hex_pico_dma_clear_errors(uint);
