#include "nilframework_stm32_hal.h"
#include "nilframework_stm32_utilities.h"
int32_t hex_stm32_unique_id(uint8_t *bytes,int32_t length){if(!bytes || length!=12)return -2;uint32_t words[3]={HAL_GetUIDw0(),HAL_GetUIDw1(),HAL_GetUIDw2()};for(int i=0;i<12;i++)bytes[i]=(uint8_t)(words[i/4]>>(8*(i%4)));return 0;}
uint32_t hex_stm32_device_id(void){return HAL_GetDEVID();}
uint32_t hex_stm32_revision_id(void){return HAL_GetREVID();}
#if defined(HAL_RTC_MODULE_ENABLED)
static RTC_HandleTypeDef *rtc;static int registers;
int hex_stm32_backup_init(const HexStm32BackupConfig *config){if(rtc)return -3;if(!config || config->version!=1 || !config->rtc || config->register_count<1)return -2;
 int maximum;
#if defined(RTC_BKP_DR31)
 maximum=32;
#elif defined(RTC_BKP_DR19)
 maximum=20;
#elif defined(RTC_BKP_DR4)
 maximum=5;
#else
 return -6;
#endif
 if(config->register_count>maximum)return -2;RTC_HandleTypeDef *next=(RTC_HandleTypeDef*)config->rtc;if(next->Instance!=RTC || next->State!=HAL_RTC_STATE_READY)return -2;rtc=next;registers=config->register_count;return 0;}
int32_t hex_stm32_backup_size(void){return rtc?registers*4:-6;}
static int range(uint32_t position,const uint8_t *bytes,int32_t length){if(!rtc)return -6;if(length<0 || (!bytes && length) || position>(uint32_t)registers*4 || (uint32_t)length>(uint32_t)registers*4-position)return -2;return 0;}
int32_t hex_stm32_backup_read(uint32_t position,uint8_t *bytes,int32_t length){int e=range(position,bytes,length);if(e<0)return e;for(int i=0;i<length;i++){uint32_t offset=position+(uint32_t)i;bytes[i]=(uint8_t)(HAL_RTCEx_BKUPRead(rtc,offset/4)>>(8*(offset%4)));}return 0;}
int32_t hex_stm32_backup_write(uint32_t position,const uint8_t *bytes,int32_t length){int e=range(position,bytes,length);if(e<0)return e;int i=0;while(i<length){uint32_t offset=position+(uint32_t)i,index=offset/4,value=HAL_RTCEx_BKUPRead(rtc,index);do{unsigned shift=8*(offset%4);value=(value&~(UINT32_C(255)<<shift))|((uint32_t)bytes[i++]<<shift);offset++;}while(i<length && offset/4==index);HAL_RTCEx_BKUPWrite(rtc,index,value);}return 0;}
#else
int hex_stm32_backup_init(const HexStm32BackupConfig *config){(void)config;return -6;}
int32_t hex_stm32_backup_size(void){return -6;}
int32_t hex_stm32_backup_read(uint32_t position,uint8_t *bytes,int32_t length){(void)position;(void)bytes;(void)length;return -6;}
int32_t hex_stm32_backup_write(uint32_t position,const uint8_t *bytes,int32_t length){(void)position;(void)bytes;(void)length;return -6;}
#endif
