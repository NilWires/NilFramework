#include "nilframework_volumes.h"
#include "nilframework_sdcard.h"
#include "../storage-events/model.c"
static int present,volume_fault;
void volume_model_fault(int value){volume_fault=value;}
int volume_model_change(int value,int notify){present=value;return notify?hex_storage_event_post(0,value?1:2,1):0;}
static int enumerate(int ordinal,HexVolumeInfo *out){if(volume_fault==4){volume_fault=0;return -8;}if(ordinal<0 || ordinal>=1+present)return 0;*out=(HexVolumeInfo){ordinal==0 && present?'D':'I',ordinal==0 && present?2:3,ordinal==0 && present?INT64_C(68719476736):INT64_C(1048576)};if(volume_fault==1){out->total_bytes=-1;volume_fault=0;}else if(volume_fault==2){out->type=7;volume_fault=0;}else if(volume_fault==3 && ordinal==1){out->letter='D';volume_fault=0;}return 1;}
static int filesystem(int ordinal,char *name,int capacity){if(capacity!=32)__builtin_trap();if(ordinal>1)return 0;if(volume_fault==5){volume_fault=0;return 33;}if(volume_fault==6){name[0]=(char)0xff;name[1]=0;volume_fault=0;return 1;}const char *value=ordinal?"LittleFS":"FAT";int n=0;do{name[n]=value[n];}while(value[n++]);return n-1;}
#ifdef STORAGE_MODEL_ORIGINAL
static int card_opened,card_token;
extern int32_t volume_model_core_card_open(int32_t,int32_t,int32_t,int32_t,int32_t);
int32_t hex_sdcard_open(int32_t slot,int32_t kind,int32_t width,int32_t bus,int32_t pin){int token=volume_model_core_card_open(slot,kind,width,bus,pin);if(token>0)card_token=token;return token;}
static int card_open(const HexSdCardConfig *config,uintptr_t *out){if(card_opened || config->slot || config->interface!=2 || config->width || config->bus!=1 || config->chip_select!=22)return -8;card_opened=1;*out=1;return 0;}
static int card_mount(uintptr_t handle){if(handle!=1 || !card_opened || present)return -8;return volume_model_change(1,1)==1?0:-8;}
static int card_unmount(uintptr_t handle){if(handle!=1 || !card_opened || !present)return -8;return volume_model_change(0,1)==1?0:-8;}
static int card_close(uintptr_t handle){if(handle!=1 || !card_opened || present)return -8;card_opened=0;return 0;}
int volume_model_cleanup_card(void){if(!card_token)return 0;if(hex_sdcard_state(card_token)==1 && hex_sdcard_unmount(card_token)<0)return -8;int result=hex_sdcard_close(card_token);if(result==0)card_token=0;return result;}
#endif
int run_volumes(void){static int volume_ready;if(!volume_ready){
#ifndef VOLUME_MODEL_UNAVAILABLE
 HexVolumeOps value={enumerate,filesystem};if(hex_volumes_init(0,&value)!=-2 || hex_volumes_init(1,0)!=-2 || hex_volumes_init(1,&value)!=0)return 1;value.enumerate=0;if(hex_volumes_init(1,&value)!=-3)return 2;
#else
 (void)enumerate;(void)filesystem;
#endif
#ifdef STORAGE_MODEL_ORIGINAL
 HexSdCardOps card={1,card_open,card_mount,card_unmount,card_close};if(hex_sdcard_init(1,&card)!=0)return 3;
#endif
 volume_ready=1;}return run_storage_events();}
