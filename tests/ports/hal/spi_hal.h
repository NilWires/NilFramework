#ifndef NILFRAMEWORK_MODEL_SPI_HAL_H
#define NILFRAMEWORK_MODEL_SPI_HAL_H
#include "sdk_model.h"
#define SPI_HOST_MAX 3
int spi_hal_master_cal_clock(int source,int requested,int duty);
#endif
