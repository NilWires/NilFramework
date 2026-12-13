#ifndef SETTINGS_PROVIDERS_H
#define SETTINGS_PROVIDERS_H
#include <stdint.h>
#include <stdbool.h>
#include <stddef.h>
#if defined(NILFRAMEWORK_RP2354)
#include "pico/platform.h"
#define PICO_FLASH_SIZE_BYTES 2097152u
#define XIP_BASE UINT32_C(0x11000000)
#define HEX_SETTINGS_IMAGE_END 4096u
void flash_range_erase(uint32_t,size_t),flash_range_program(uint32_t,const uint8_t*,size_t);
int flash_safe_execute(void(*)(void*),void*,uint32_t);
uint get_core_num(void),__get_current_exception(void);
#else
#include "sdk_model.h"
typedef void *TaskHandle_t;
TaskHandle_t xTaskGetCurrentTaskHandle(void);int xPortInIsrContext(void);
typedef uint32_t nvs_handle_t;
#define NVS_READWRITE 1
#define ESP_ERR_NVS_NOT_FOUND 0x1102
int nvs_flash_init_partition(const char*),nvs_open_from_partition(const char*,const char*,int,nvs_handle_t*),nvs_get_blob(nvs_handle_t,const char*,void*,size_t*),nvs_set_blob(nvs_handle_t,const char*,const void*,size_t),nvs_commit(nvs_handle_t);
void nvs_close(nvs_handle_t);
#define FLASH_BASE UINT32_C(0x08000000)
#define FLASH_END UINT32_C(0x080fffff)
#define FLASH_TYPEERASE_SECTORS 1
#define FLASH_TYPEPROGRAM_WORD 2
#define IS_VOLTAGERANGE(v) ((v)>=1&&(v)<=4)
typedef struct{uint32_t TypeErase,Sector,NbSectors,VoltageRange;}FLASH_EraseInitTypeDef;
uint32_t __get_IPSR(void);
int HAL_FLASH_Unlock(void),HAL_FLASH_Lock(void),HAL_FLASHEx_Erase(FLASH_EraseInitTypeDef*,uint32_t*),HAL_FLASH_Program(uint32_t,uint32_t,uint64_t);
#endif
#endif
