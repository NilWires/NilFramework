#ifdef SD_MODEL_FILE_ACCESS
#define _POSIX_C_SOURCE 200809L
#endif
#include "nilframework_sdcard.h"
static int opened,mounted;
#ifdef SD_MODEL_FILE_ACCESS
#define DIRECTORY_MODEL_ACCESS(path) (mounted || !((path)[0]=='/' && (path)[1]=='s' && (path)[2]=='d' && (!(path)[3] || (path)[3]=='/')))
#include "../directories/vfs_model.c"
#else
#include "../directories/model.c"
#endif
static int sd_open(const HexSdCardConfig *config,uintptr_t *out){if(opened || config->slot)return -8;
#ifdef SD_MODEL_FILE_ACCESS
 if(config->interface!=2 || config->width || config->bus!=1 || config->chip_select!=26)return -8;
#else
 if(config->interface!=1 || config->width!=4 || config->bus || config->chip_select)return -8;
#endif
 opened=1;*out=1;return 0;}
static int mounts;int sd_model_mounts(void){return mounts;}
static int sd_mount(uintptr_t handle){if(handle!=1 || !opened || mounted)return -8;mounted=1;mounts++;return 0;}
static int sd_unmount(uintptr_t handle){if(handle!=1 || !opened || !mounted || live)return -8;
#ifdef SD_MODEL_FILE_ACCESS
 Node *text=find("D:\\file2.txt");if(!find("D:\\newname.txt") || find("D:\\file1.txt") || find("D:\\Folder11") || !find("D:\\folder1") || !text || text->length<400)return -8;
#endif
 mounted=0;return 0;}
static int sd_close(uintptr_t handle){if(handle!=1 || !opened || mounted)return -8;opened=0;return 0;}
int32_t hex_thread_sleep_ms(int32_t ms){return ms<0?-6:0;}
int run_sd_mount(void){static int initialized;if(!initialized){HexSdCardOps value={1,sd_open,sd_mount,sd_unmount,sd_close};if(hex_sdcard_init(1,&value))return 1;initialized=1;}int result=run_directories();return result?result:opened || mounted?7:0;}
