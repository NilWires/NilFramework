/* Real vendor types/macros, mocked Flash calls and mapped factory/register RAM. */
#include "nilframework_stm32_hal.h"
#include "nilframework_settings.h"
const uintptr_t model_regions[]={(uintptr_t)FLASH,FLASHSIZE_BASE,FLASH_BASE};
static uint32_t first,last,erase_size,page_size,bank_size;
static int locked=1,erases,programs;
void abort(void){__builtin_trap();}
HAL_StatusTypeDef HAL_FLASH_Unlock(void){locked=0;return HAL_OK;}
HAL_StatusTypeDef HAL_FLASH_Lock(void){locked=1;return HAL_OK;}
HAL_StatusTypeDef HAL_FLASHEx_Erase(FLASH_EraseInitTypeDef*c,uint32_t*err){
 uint32_t address,n;
#if defined(NILFRAMEWORK_STM32_H7)
 if(c->TypeErase!=FLASH_TYPEERASE_SECTORS||c->NbSectors!=1||c->Banks!=FLASH_BANK_1)return HAL_ERROR;
 address=FLASH_BASE+c->Sector*131072;n=131072;
#else
 if(c->TypeErase!=FLASH_TYPEERASE_PAGES||c->NbPages!=4096/page_size)return HAL_ERROR;
 uint32_t offset=0;
#if defined(FLASH_BANK_2)
 if(c->Banks==FLASH_BANK_2)offset=bank_size;else
#endif
 if(c->Banks!=FLASH_BANK_1)return HAL_ERROR;
 address=FLASH_BASE+offset+c->Page*page_size;n=c->NbPages*page_size;
#endif
 if(locked||(address!=first&&address!=last)||n!=erase_size)return HAL_ERROR;
 for(uint32_t i=0;i<n;i++)((uint8_t*)(uintptr_t)address)[i]=255;
 erases++;*err=UINT32_MAX;return HAL_OK;
}
#if defined(NILFRAMEWORK_STM32_H7)
HAL_StatusTypeDef HAL_FLASH_Program(uint32_t kind,uint32_t address,uint32_t data){
 if(kind!=FLASH_TYPEPROGRAM_FLASHWORD||address%32)return HAL_ERROR;
 const uint8_t*src=(const uint8_t*)(uintptr_t)data;int n=32;
#else
HAL_StatusTypeDef HAL_FLASH_Program(uint32_t kind,uint32_t address,uint64_t data){
 if(kind!=FLASH_TYPEPROGRAM_DOUBLEWORD||address%8)return HAL_ERROR;
 const uint8_t*src=(const uint8_t*)&data;int n=8;
#endif
 if(locked||!((address>=first&&address+n<=first+4096)||(address>=last&&address+n<=last+4096)))return HAL_ERROR;
 uint8_t*dst=(uint8_t*)(uintptr_t)address;
 for(int i=0;i<n;i++){if((dst[i]&src[i])!=src[i])return HAL_ERROR;dst[i]=src[i];}
 programs++;return HAL_OK;
}
#define CHECK(x) do{if(!(x))return __LINE__;}while(0)
int run_family_settings(int dual){
#if defined(NILFRAMEWORK_STM32_G0)
 *(volatile uint32_t*)FLASHSIZE_BASE=128;page_size=2048;bank_size=131072;
#elif defined(NILFRAMEWORK_STM32_G4)
#if defined(STM32G491xx) || defined(STM32G474xx)
 *(volatile uint16_t*)FLASHSIZE_BASE=512;
#if defined(FLASH_OPTR_DBANK)
 bank_size=dual?262144:524288;
 if(dual)FLASH->OPTR|=FLASH_OPTR_DBANK;else FLASH->OPTR&=~FLASH_OPTR_DBANK;
 page_size=dual?2048:4096;
#else
 page_size=2048;bank_size=524288;
#endif
#else
 *(volatile uint16_t*)FLASHSIZE_BASE=128;page_size=2048;bank_size=131072;
#endif
#else
 *(volatile uint16_t*)FLASHSIZE_BASE=1024;page_size=0;bank_size=1048576;
#endif
 (void)dual;erase_size=4096;uint32_t voltage=0,unit=page_size;
#if defined(NILFRAMEWORK_STM32_H7)
 erase_size=unit=131072;voltage=FLASH_VOLTAGE_RANGE_3;
#endif
 first=FLASH_BASE+FLASH_SIZE-erase_size*2;last=first+erase_size;
 for(uint32_t i=first;i<last+erase_size;i++)*(uint8_t*)(uintptr_t)i=255;
 CHECK(hex_stm32_settings_init(first, (first-FLASH_BASE)/unit,last,(last-FLASH_BASE)/unit,voltage,first+1)==-2);
 CHECK(hex_stm32_settings_init(first,(first-FLASH_BASE)/unit,last,(last-FLASH_BASE)/unit,voltage,FLASH_BASE+32768)==0);
 int token=hex_settings_open();CHECK(token>0);uint8_t k[]={1},a[]={2,3,4},b[3];
 CHECK(hex_settings_write(token,k,1,a,3)==0);CHECK(locked&&erases==1&&programs>0);
 CHECK(hex_settings_close(token)==0);token=hex_settings_open();CHECK(token>0);
 CHECK(hex_settings_read(token,k,1,b,3)==3&&b[0]==2&&b[1]==3&&b[2]==4);
 a[0]=7;CHECK(hex_settings_write(token,k,1,a,3)==0&&locked&&erases==2);
 CHECK(hex_settings_close(token)==0);token=hex_settings_open();CHECK(token>0);
 CHECK(hex_settings_read(token,k,1,b,3)==3&&b[0]==7);CHECK(hex_settings_close(token)==0);
 return 0;
}
