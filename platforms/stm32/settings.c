#include "nilframework_platform.h"
#include "nilframework_settings.h"
#include "nilframework_stm32_hal.h"
#if !defined(NILFRAMEWORK_STM32)
#error Wrong settings backend
#endif
typedef struct {
  uint32_t addresses[2], sectors[2], voltage, image_end;
  int initialized;
} State;
static State state;
static int owner(void *s) {
  (void)s;
  return __get_IPSR() == 0;
}
static int open_store(void *s) {
  (void)s;
  return 0;
}
static void close_store(void *s) { (void)s; }
static int range(int b, int at, int n) {
  return b >= 0 && b < 2 && at >= 0 && n >= 0 && at <= 4096 - n;
}
static int read_store(void *s, int bank, int at, uint8_t *out, int n) {
  State *p = s;
  if (!range(bank, at, n) || (!out && n))
    return -2;
  const uint8_t *src =
      (const uint8_t *)(uintptr_t)(p->addresses[bank] + (uint32_t)at);
  for (int i = 0; i < n; i++)
    out[i] = src[i];
  return 0;
}

static void invalidate(uint32_t address,int n){
#if defined(NILFRAMEWORK_STM32_H7)
 if(SCB->CCR&SCB_CCR_DC_Msk)SCB_InvalidateDCache_by_Addr((uint32_t*)(uintptr_t)address,n);
#elif defined(FLASH_ACR_DCEN) && defined(__HAL_FLASH_DATA_CACHE_RESET)
 (void)address;(void)n;
 if(FLASH->ACR&FLASH_ACR_DCEN){__HAL_FLASH_DATA_CACHE_DISABLE();__HAL_FLASH_DATA_CACHE_RESET();__HAL_FLASH_DATA_CACHE_ENABLE();}
#else
 (void)address;(void)n;
#endif
}
static uint32_t total_bytes(void){
#if HX_STM32_MODERN
 return FLASH_SIZE;
#else
 return FLASH_END+1u-FLASH_BASE;
#endif
}
static int geometry(uint32_t unit,uint32_t*address,uint32_t*erase_bytes,uint32_t*bank,uint32_t*local){
 uint32_t total=total_bytes();if(!total||total>2097152u)return 0;
#if defined(NILFRAMEWORK_STM32_G0)||defined(NILFRAMEWORK_STM32_G4)
 uint32_t page=FLASH_PAGE_SIZE,bank_bytes=FLASH_BANK_SIZE;
#if defined(FLASH_OPTR_BFB2)
 if(FLASH->OPTR&FLASH_OPTR_BFB2)return 0; /* Swapped boot banks require a board-specific translation. */
#endif
#if defined(NILFRAMEWORK_STM32_G4) && defined(FLASH_OPTR_DBANK)
 if(!(FLASH->OPTR&FLASH_OPTR_DBANK)){page=FLASH_PAGE_SIZE_128_BITS;bank_bytes=total;}
#endif
 if(!page||page>4096||4096%page||!bank_bytes||unit>=total/page)return 0;
 uint32_t offset=unit*page;if(offset%4096||offset>total-4096)return 0;
 *address=FLASH_BASE+offset;*erase_bytes=4096;*local=(offset%bank_bytes)/page;
 *bank=FLASH_BANK_1;
#if defined(FLASH_BANK_2)
 if(offset>=bank_bytes)*bank=FLASH_BANK_2;
#else
 if(offset>=bank_bytes)return 0;
#endif
 return 1;
#elif defined(NILFRAMEWORK_STM32_H7)
#if defined(FLASH_OPTSR_SWAP_BANK)
 if(FLASH->OPTSR_CUR&FLASH_OPTSR_SWAP_BANK)return 0;
#endif
 if(!FLASH_SECTOR_SIZE||unit>=total/FLASH_SECTOR_SIZE)return 0;
 uint32_t offset=unit*FLASH_SECTOR_SIZE;*address=FLASH_BASE+offset;*erase_bytes=FLASH_SECTOR_SIZE;*local=(offset%FLASH_BANK_SIZE)/FLASH_SECTOR_SIZE;*bank=FLASH_BANK_1;
#if defined(FLASH_BANK_2)
 if(offset>=FLASH_BANK_SIZE)*bank=FLASH_BANK_2;
#endif
 return 1;
#else
 if(unit>11)return 0;uint32_t offset=unit<4?unit*16384:unit==4?65536:131072+(unit-5)*131072;uint32_t size=unit<4?16384:unit==4?65536:131072;if(offset>total||size>total-offset)return 0;
 *address=FLASH_BASE+offset;*erase_bytes=size;*bank=0;*local=unit;return 1;
#endif
}
static int erase_store(void*s,int index){State*p=s;if(index<0||index>1)return -2;uint32_t address,bytes,bank,local;if(!geometry(p->sectors[index],&address,&bytes,&bank,&local)||address!=p->addresses[index])return -8;
 if(HAL_FLASH_Unlock()!=HAL_OK)return -8;
 FLASH_EraseInitTypeDef c={0};
#if defined(NILFRAMEWORK_STM32_G0)||defined(NILFRAMEWORK_STM32_G4)
 c.TypeErase=FLASH_TYPEERASE_PAGES;c.Banks=bank;c.Page=local;
 uint32_t page=FLASH_PAGE_SIZE;
#if defined(NILFRAMEWORK_STM32_G4)&&defined(FLASH_OPTR_DBANK)
 if(!(FLASH->OPTR&FLASH_OPTR_DBANK))page=FLASH_PAGE_SIZE_128_BITS;
#endif
 c.NbPages=bytes/page;
#else
 c.TypeErase=FLASH_TYPEERASE_SECTORS;c.Sector=local;c.NbSectors=1;c.VoltageRange=p->voltage;
#if defined(NILFRAMEWORK_STM32_H7)
 c.Banks=bank;
#endif
#endif
 uint32_t error=UINT32_MAX;int e=HAL_FLASHEx_Erase(&c,&error)==HAL_OK?0:-8;invalidate(address,(int)bytes);if(HAL_FLASH_Lock()!=HAL_OK)e=-8;return e;
}
static int program(void*s,int bank,int at,const uint8_t*in,int n){State*p=s;if(!range(bank,at,n)||at%256||n!=256||!in)return -2;if(HAL_FLASH_Unlock()!=HAL_OK)return -8;int e=0;
#if defined(NILFRAMEWORK_STM32_H7)
 _Alignas(32) uint32_t block[FLASH_NB_32BITWORD_IN_FLASHWORD];const int stride=sizeof(block);
 for(int i=0;i<n;i+=stride){for(int j=0;j<stride/4;j++)block[j]=(uint32_t)in[i+j*4]|(uint32_t)in[i+j*4+1]<<8|(uint32_t)in[i+j*4+2]<<16|(uint32_t)in[i+j*4+3]<<24;if(HAL_FLASH_Program(FLASH_TYPEPROGRAM_FLASHWORD,p->addresses[bank]+(uint32_t)(at+i),(uint32_t)(uintptr_t)block)!=HAL_OK){e=-8;break;}}
#elif defined(NILFRAMEWORK_STM32_G0)||defined(NILFRAMEWORK_STM32_G4)
 for(int i=0;i<n;i+=8){uint64_t value=0;for(int j=0;j<8;j++)value|=(uint64_t)in[i+j]<<(8*j);if(HAL_FLASH_Program(FLASH_TYPEPROGRAM_DOUBLEWORD,p->addresses[bank]+(uint32_t)(at+i),value)!=HAL_OK){e=-8;break;}}
#else
 for(int i=0;i<n;i+=4){uint32_t value=(uint32_t)in[i]|(uint32_t)in[i+1]<<8|(uint32_t)in[i+2]<<16|(uint32_t)in[i+3]<<24;if(HAL_FLASH_Program(FLASH_TYPEPROGRAM_WORD,p->addresses[bank]+(uint32_t)(at+i),value)!=HAL_OK){e=-8;break;}}
#endif
 invalidate(p->addresses[bank]+(uint32_t)at,n);if(HAL_FLASH_Lock()!=HAL_OK)e=-8;return e;
}
int hex_stm32_settings_init(uint32_t a,uint32_t sa,uint32_t b,uint32_t sb,uint32_t voltage,uint32_t image_end){uint32_t total=total_bytes(),aa,as,ab,al,ba,bs,bb,bl;if(!owner(0)||sa==sb||image_end<FLASH_BASE||image_end>FLASH_BASE+total||!geometry(sa,&aa,&as,&ab,&al)||!geometry(sb,&ba,&bs,&bb,&bl))return -2;
#if !defined(NILFRAMEWORK_STM32_G0)&&!defined(NILFRAMEWORK_STM32_G4)
 if(!IS_VOLTAGERANGE(voltage))return -2;
#else
 if(voltage!=0)return -2; /* VoltageRange is not an option in the page-erase HAL. */
#endif
 if(a!=aa||b!=ba||a<image_end||b<image_end||(a<b?b-a<as:a-b<bs))return -2;
 if(state.initialized&&(state.addresses[0]!=a||state.addresses[1]!=b||state.sectors[0]!=sa||state.sectors[1]!=sb||state.voltage!=voltage||state.image_end!=image_end))return -3;
 if(!state.initialized){state.addresses[0]=a;state.addresses[1]=b;state.sectors[0]=sa;state.sectors[1]=sb;state.voltage=voltage;state.image_end=image_end;}
 static const HexSettingsOps ops={owner,open_store,close_store,read_store,erase_store,program};HexSettingsConfig c={1,&ops,&state};int e=hex_settings_init(&c);if(!e)state.initialized=1;return e;
}
