#ifndef PICO_DMA_MODEL_H
#define PICO_DMA_MODEL_H
#include <stdbool.h>
#include <stdint.h>
void pico_dma_reset(void);
int pico_dma_claimed(void);
int pico_dma_fault(void);
void pico_dma_pause(bool);
void pico_dma_limit(int);
void pico_dma_inject_error(void);
void pico_dma_error_on_completion(bool);
void pico_i2c_fault(int after, uint32_t source);
void pico_i2c_hold_stop(bool);
uint32_t pico_i2c_commands(int bus);
uint16_t pico_i2c_command(int bus, uint32_t index);
int run_pico_async_tests(void);
#endif
