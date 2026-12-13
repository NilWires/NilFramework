#ifndef MOCK_SPI_H
#define MOCK_SPI_H
#include "pico/platform.h"
typedef struct spi_inst
{
    int bus;
} spi_inst_t;
extern spi_inst_t mock_spi[2];
#define spi0 (&mock_spi[0])
#define spi1 (&mock_spi[1])
typedef enum
{
    SPI_CPOL_0,
    SPI_CPOL_1
} spi_cpol_t;
typedef enum
{
    SPI_CPHA_0,
    SPI_CPHA_1
} spi_cpha_t;
typedef enum
{
    SPI_LSB_FIRST,
    SPI_MSB_FIRST
} spi_order_t;
uint spi_init(spi_inst_t *, uint);
void spi_deinit(spi_inst_t *);
uint spi_set_baudrate(spi_inst_t *, uint);
void spi_set_format(spi_inst_t *, uint, spi_cpol_t, spi_cpha_t, spi_order_t);
bool spi_is_writable(const spi_inst_t *);
bool spi_is_readable(const spi_inst_t *);
bool spi_is_busy(const spi_inst_t *);
uint spi_get_dreq(spi_inst_t *, bool);
#endif
