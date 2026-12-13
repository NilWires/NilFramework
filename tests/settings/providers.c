#include "providers.h"
#include "nilframework_settings.h"
static int initialized,budget=-1,resources;
void model_settings_fail(int n){budget=n;}
int model_settings_resources(void){return resources;}
#if defined(NILFRAMEWORK_ESP32)
static uint8_t durable[2][4096],pending[4096];static int pending_bank=-1;
TaskHandle_t xTaskGetCurrentTaskHandle(void){return(void*)(uintptr_t)1;}int xPortInIsrContext(void){return 0;}
int nvs_flash_init_partition(const char*p){(void)p;return 0;}
int nvs_open_from_partition(const char*p,const char*n,int mode,nvs_handle_t*h){(void)p;(void)n;(void)mode;if(resources)return -1;resources++;*h=1;pending_bank=-1;return 0;}
void nvs_close(nvs_handle_t h){(void)h;resources--;pending_bank=-1;}
int nvs_get_blob(nvs_handle_t h,const char*k,void*out,size_t*n){(void)h;int bank=k[8]=='1';if(*n<4096)return -1;for(int i=0;i<4096;i++)((uint8_t*)out)[i]=durable[bank][i];*n=4096;return 0;}
int nvs_set_blob(nvs_handle_t h,const char*k,const void*in,size_t n){(void)h;if(n!=4096)return -1;if(budget>=0&&budget<4096)return -1;pending_bank=k[8]=='1';for(int i=0;i<4096;i++)pending[i]=((const uint8_t*)in)[i];return 0;}
int nvs_commit(nvs_handle_t h){(void)h;if(pending_bank<0)return -1;for(int i=0;i<4096;i++)durable[pending_bank][i]=pending[i];pending_bank=-1;return budget==-2?-1:0;}
int model_settings_init(void){
 if(!initialized){for(int i=0;i<8192;i++)((uint8_t*)durable)[i]=255;initialized=1;}
 /* ESP-IDF NVS namespaces are limited to 15 characters. Keep the renamed
  * product's overlong spelling as a refusal check, not as the test store. */
 if(hex_esp32_settings_init("nvs","nilframework_test")!=-2)return -1;
 return hex_esp32_settings_init("nvs","nilfw_test");
}
#else
static int unlocked,write_error,in_safe;
static void fill(uint32_t address,uint32_t n){uint8_t*p=(uint8_t*)(uintptr_t)address;for(uint32_t i=0;i<n;i++)p[i]=255;}
static int write_data(uint32_t address,const uint8_t*p,int n){uint8_t*out=(uint8_t*)(uintptr_t)address;for(int i=0;i<n;i++){if(budget==0)return -1;if(budget>0)budget--;if((out[i]&p[i])!=p[i])return -1;out[i]=p[i];}return 0;}
#if defined(NILFRAMEWORK_RP2354)
uint get_core_num(void){return 0;}uint __get_current_exception(void){return 0;}
void flash_range_erase(uint32_t offset,size_t n){if(!in_safe||offset%4096||n!=4096){write_error=1;return;}fill(XIP_BASE+offset,(uint32_t)n);}
void flash_range_program(uint32_t offset,const uint8_t*p,size_t n){if(!in_safe||offset%256||n!=256||write_data(XIP_BASE+offset,p,(int)n))write_error=1;}
int flash_safe_execute(void(*fn)(void*),void*ctx,uint32_t timeout){(void)timeout;in_safe=1;write_error=0;fn(ctx);in_safe=0;return write_error?-1:0;}
int model_settings_init(void){(void)unlocked;if(!initialized){fill(XIP_BASE,2097152);initialized=1;}return hex_rp2354_settings_init(2097152-8192,2097152-4096);}
#else
uint32_t __get_IPSR(void){return 0;}
int HAL_FLASH_Unlock(void){unlocked=1;return 0;}int HAL_FLASH_Lock(void){unlocked=0;return 0;}
int HAL_FLASHEx_Erase(FLASH_EraseInitTypeDef*c,uint32_t*error){if(!unlocked||c->NbSectors!=1||c->Sector<10||c->Sector>11)return HAL_ERROR;fill(FLASH_BASE+131072+(c->Sector-5)*131072,131072);*error=UINT32_MAX;return HAL_OK;}
int HAL_FLASH_Program(uint32_t mode,uint32_t addr,uint64_t value){(void)write_error;(void)in_safe;if(!unlocked||mode!=FLASH_TYPEPROGRAM_WORD)return HAL_ERROR;uint8_t b[4];for(int i=0;i<4;i++)b[i]=(uint8_t)(value>>(i*8));return write_data(addr,b,4)?HAL_ERROR:HAL_OK;}
int model_settings_init(void){if(!initialized){fill(FLASH_BASE,1048576);initialized=1;}return hex_stm32_settings_init(FLASH_BASE+786432,10,FLASH_BASE+917504,11,3,FLASH_BASE+65536);}
#endif
#endif
