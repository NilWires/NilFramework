#include "nilframework_i2s.h"
#include "nilframework_sdcard.h"
#include "nilframework_files.h"
#include "nilframework_runtime.h"
#include <stdalign.h>
/* A deterministic PCM source/sink and RAM volume, not electrical I2S/PDM,
   GPIO MMIO, DMA silicon or an ESP-IDF emulator. */
static int pin_owner[40],spi_pins[3],audio_pins[5];
static int sd_opened,mounted,audio_opened,file_opened,file_exists,file_position,file_length;
static int audio_opens,audio_closes,sd_opens,sd_closes,file_opens,file_closes;
static int sd_token,capture_count,transmit_count,transmit_calls,errors,sleeps;
static uint8_t file_data[32768];
static int equal(const char *a,const char *b){while(*a && *a==*b){a++;b++;}return *a==*b;}
static void le16(int at,int value){file_data[at]=(uint8_t)value;file_data[at+1]=(uint8_t)(value>>8);}
static void le32(int at,int value){for(int i=0;i<4;i++)file_data[at+i]=(uint8_t)(value>>(8*i));}
static int u16(int at){return file_data[at]+256*file_data[at+1];}
static int u32(int at){return (int)((uint32_t)file_data[at]|(uint32_t)file_data[at+1]<<8|(uint32_t)file_data[at+2]<<16|(uint32_t)file_data[at+3]<<24);}
static int pins(int *values,int count,int owner,int claim){for(int i=0;i<count;i++){int pin=values[i];if(pin<0 || pin>=40 || (claim?pin_owner[pin]!=0:pin_owner[pin]!=owner))return -3;for(int j=0;j<i;j++)if(values[j]==pin)return -2;}for(int i=0;i<count;i++)pin_owner[values[i]]=claim?owner:0;return 0;}
int32_t hex_esp32_bus_function(int32_t function,int32_t pin,int32_t write){int bus=(function>>8)&255,signal=function&255;if(function>>16!=1 || bus!=1 || signal>2)return -6;if(write){if(sd_opened || pin<0 || pin>=40 || pin_owner[pin])return -3;spi_pins[signal]=pin;return 0;}return spi_pins[signal];}
int32_t hex_esp32_uart_function(int32_t f,int32_t p,int32_t w){(void)f;(void)p;(void)w;return -6;}
int32_t hex_esp32_analog_function(int32_t f,int32_t p,int32_t w){(void)f;(void)p;(void)w;return -6;}
static int audio_route(int bus,int signal,int pin,int write){if(bus!=1)return -6;if(write){if(pin<0 || pin>=40 || pin_owner[pin])return -3;audio_pins[signal]=pin;return 0;}return audio_pins[signal];}
static int sd_open(const HexSdCardConfig *config,uintptr_t *out){if(sd_opened || config->slot || config->interface!=2 || config->bus!=1 || config->chip_select!=5 || spi_pins[0]!=23 || spi_pins[1]!=19 || spi_pins[2]!=18)return -8;int assigned[4]={23,19,18,5};int result=pins(assigned,4,1,1);if(result<0)return result;sd_opened=1;sd_opens++;*out=22;return 0;}
static int sd_mount(uintptr_t handle){if(handle!=22 || !sd_opened || mounted)return -8;mounted=1;return 0;}
static int sd_unmount(uintptr_t handle){if(handle!=22 || !sd_opened || !mounted || file_opened)return -3;mounted=0;return 0;}
static int sd_close(uintptr_t handle){if(handle!=22 || !sd_opened || mounted)return -8;int assigned[4]={23,19,18,5};if(pins(assigned,4,1,0)<0)return -8;sd_opened=0;sd_closes++;return 0;}
extern int32_t audio_model_core_sd_open(int32_t,int32_t,int32_t,int32_t,int32_t);
int32_t hex_sdcard_open(int32_t slot,int32_t kind,int32_t width,int32_t bus,int32_t pin){int token=audio_model_core_sd_open(slot,kind,width,bus,pin);if(token>0)sd_token=token;return token;}
static int audio_open(const HexI2sSettings *settings,uintptr_t *out,int *frame){if(audio_opened || settings->bus!=1 || settings->channels!=4 || settings->format!=1)return -8;
#ifdef AUDIO_MODEL_CAPTURE
 if(settings->rate!=8000 || settings->mode!=73 || settings->bits!=8 || audio_pins[2]!=0 || audio_pins[4]!=34)return -8;int assigned[2]={0,34};int result=pins(assigned,2,2,1);*frame=1;
#else
 if(settings->rate!=16000 || settings->mode!=5 || settings->bits!=16 || settings->buffer_bytes!=40000 || audio_pins[1]!=32 || audio_pins[2]!=25 || audio_pins[3]!=33)return -8;int assigned[3]={32,25,33};int result=pins(assigned,3,2,1);*frame=2;
#endif
 if(result<0)return result;audio_opened=1;audio_opens++;*out=11;return 0;}
static int audio_transfer(uintptr_t handle,int read,uint8_t *data,int length,int *count){if(handle!=11 || !audio_opened)return -8;
#ifdef AUDIO_MODEL_CAPTURE
 if(!read || length!=8000 || capture_count)return -8;for(int i=0;i<length;i++)data[i]=(uint8_t)i;capture_count=length;
#else
 if(read || length<1 || transmit_count>20010-length)return -8;for(int i=0;i<length;i++)if(data[i]!=(uint8_t)(transmit_count+i)){errors++;return -8;}transmit_count+=length;transmit_calls++;
#endif
 *count=length;return 0;}
static int audio_close(uintptr_t handle){if(handle!=11 || !audio_opened)return -8;
#ifdef AUDIO_MODEL_CAPTURE
 int assigned[2]={0,34};int result=pins(assigned,2,2,0);
#else
 int assigned[3]={32,25,33};int result=pins(assigned,3,2,0);
#endif
 if(result<0)return result;audio_opened=0;audio_closes++;return 0;}
static int file_open(const char *path,int mode,int access,int share,uintptr_t *out){(void)share;if(!mounted || file_opened)return -8;
#ifdef AUDIO_MODEL_CAPTURE
 if(!equal(path,"D:\\output.wav") || mode!=1 || access!=3 || file_exists)return -8;file_length=0;file_exists=1;
#else
 if(!equal(path,"D:\\Variation-CLJ013901.wav") || mode!=3 || access!=1 || !file_exists)return -8;
#endif
 file_position=0;file_opened=1;file_opens++;*out=33;return 0;}
static int file_close(uintptr_t handle){if(handle!=33 || !file_opened)return -8;file_opened=0;file_closes++;return 0;}
static int file_read(uintptr_t handle,uint8_t *data,int count){if(handle!=33 || !file_opened || !mounted)return -8;if(count>file_length-file_position)count=file_length-file_position;for(int i=0;i<count;i++)data[i]=file_data[file_position+i];file_position+=count;return count;}
static int file_write(uintptr_t handle,const uint8_t *data,int count){if(handle!=33 || !file_opened || !mounted || count>32768-file_position)return -8;for(int i=0;i<count;i++)file_data[file_position+i]=data[i];file_position+=count;if(file_length<file_position)file_length=file_position;return count;}
static int file_seek(uintptr_t handle,int offset,int origin){if(handle!=33 || !file_opened)return -8;int base=origin==0?0:origin==1?file_position:origin==2?file_length:-1;if(base<0 || offset< -base || offset>32768-base)return -2;file_position=base+offset;return file_position;}
static int file_size(uintptr_t handle){return handle==33 && file_opened?file_length:-8;}
static int file_resize(uintptr_t handle,int length){if(handle!=33 || !file_opened || length<0 || length>32768)return -8;file_length=length;return 0;}
static int file_flush(uintptr_t handle){return handle==33 && file_opened?0:-8;}
static int file_attributes(const char *path,int set,int value){(void)value;if(set)return -6;if(!mounted)return -13;if(equal(path,"D:\\"))return 16;return file_exists && (equal(path,"D:\\output.wav") || equal(path,"D:\\Variation-CLJ013901.wav"))?128:-13;}
static int file_remove(const char *path){(void)path;return -6;}
int ha_usb_debug_attached(void){return 1;} /* Explicit simulated agent presence. */
int32_t hex_thread_sleep_ms(int32_t ms){(void)ms;sleeps++;return -8;}
int64_t hex_clock_ticks(void){return 0;}
static HaContext context;alignas(max_align_t)static uint8_t arena[131072];extern void ha_entry(HaContext *,HaObject *);void abort(void){__builtin_trap();}
int run_audio_original(void){static int ready;if(!ready){HexI2sOps audio={1,audio_open,audio_transfer,audio_close,audio_route};HexSdCardOps sd={1,sd_open,sd_mount,sd_unmount,sd_close};HexFileOps files={file_open,file_close,file_read,file_write,file_seek,file_size,file_resize,file_flush,file_attributes,file_remove};if(hex_i2s_init(1,&audio) || hex_sdcard_init(1,&sd) || hex_files_init(1,&files))return 1;ready=1;}if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;size_t baseline=0;
 for(int entry=0;entry<3;entry++){if(sd_opened || audio_opened || file_opened || mounted)return 3;for(int i=0;i<40;i++)if(pin_owner[i])return 4;for(int i=0;i<3;i++)spi_pins[i]=-1;for(int i=0;i<5;i++)audio_pins[i]=-1;sd_token=capture_count=transmit_count=transmit_calls=errors=sleeps=file_position=0;file_exists=file_length=0;
#ifndef AUDIO_MODEL_CAPTURE
 for(int i=0;i<44;i++)file_data[i]=0;file_data[0]='R';file_data[1]='I';file_data[2]='F';file_data[3]='F';file_data[8]='W';file_data[9]='A';file_data[10]='V';file_data[11]='E';file_data[12]='f';file_data[13]='m';file_data[14]='t';file_data[15]=' ';file_data[36]='d';file_data[37]='a';file_data[38]='t';file_data[39]='a';le32(4,20046);le32(16,16);le16(20,1);le16(22,1);le32(24,16000);le32(28,32000);le16(32,2);le16(34,16);le32(40,20010);for(int i=0;i<20010;i++)file_data[44+i]=(uint8_t)i;file_exists=1;file_length=20054;
#else
 (void)le16;(void)le32;
#endif
 ha_entry(&context,0);
#ifdef AUDIO_MODEL_CAPTURE
 if(ha_exception_kind(&context)!=HA_EX_NOT_SUPPORTED)return 100+ha_exception_kind(&context);if(capture_count!=8000)return 200+capture_count;if(file_length!=8044)return 300+file_length;if(u32(4)!=8036)return 401;if(u32(24)!=8000)return 402;/* Upstream BitsPerSample setter writes offset 32, then BytesPerSampleFrame overwrites it. Preserve the original source bug: bits at 34 remain zero. */if(u16(32)!=1)return 500+u16(32);if(u16(34)!=0)return 600+u16(34);if(u32(40)!=8000)return 403;if(file_data[0]!='R' || file_data[8]!='W')return 5;for(int i=0;i<8000;i++)if(file_data[44+i]!=(uint8_t)i)return 6;ha_exception_clear(&context);if(!sd_token || hex_sdcard_unmount(sd_token) || hex_sdcard_close(sd_token))return 7;
#else
 (void)u16;(void)u32;if(context.pending_exception || transmit_count!=20010 || transmit_calls!=3)return 8;
#endif
 if(errors || sleeps || sd_opened || mounted || audio_opened || file_opened || audio_opens!=audio_closes || sd_opens!=sd_closes || file_opens!=file_closes || context.roots || context.value_roots || context.handles || context.eh_frames)return 9;for(int i=0;i<40;i++)if(pin_owner[i])return 10;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 11;if(entry && stats.allocated_payload_bytes!=baseline)return 12;baseline=stats.allocated_payload_bytes;}context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 13;return 0;}
