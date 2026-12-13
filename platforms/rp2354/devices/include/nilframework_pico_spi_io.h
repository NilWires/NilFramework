#ifndef NILFRAMEWORK_PICO_SPI_IO_H
#define NILFRAMEWORK_PICO_SPI_IO_H
#include "hardware/spi.h"
/* Tiny FIFO access seam; production is direct SDK register access. Tests replace
 * this header to observe FIFO traffic without reading/writing physical MMIO. */
static inline void hex_pico_spi_put(spi_inst_t *spi, uint16_t value) { spi_get_hw(spi)->dr = value; }
static inline uint16_t hex_pico_spi_get(spi_inst_t *spi) { return (uint16_t)spi_get_hw(spi)->dr; }
#endif
