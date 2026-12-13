/* Production RP adapter with SDK doubles; no peripheral emulator or hardware. */
#include "../pico_devices/adapter_tests.c"
void task_model_advance(int32_t milliseconds){now+=(uint64_t)milliseconds*1000;}
int32_t task_model_channels(void){return pico_dma_claimed();}
void task_model_pause(int32_t paused){pico_dma_pause(paused!=0);}
void task_model_error(void){pico_dma_inject_error();}
void task_model_clear_trace(void){wire_count=0;}
int32_t task_test_stage;
void task_model_stage(int32_t stage){task_test_stage=stage;}
