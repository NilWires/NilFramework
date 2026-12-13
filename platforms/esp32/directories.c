#define _POSIX_C_SOURCE 200809L
#include "nilframework_directories.h"
#include "nilframework_esp32_vfs_internal.h"
#include <dirent.h>
#include <sys/stat.h>
#include <unistd.h>
#include <stdio.h>
#include <errno.h>
#include <string.h>
enum {ARG=-2,BUSY=-3,UNSUPPORTED=-6,IO=-8,LIMIT=-9,MISSING=-13};
typedef struct {DIR *cursor;char path[HX_ESP_VFS_PATH];} VfsDirectory;
static VfsDirectory cursors[4];
static int error(void){return errno==ENOENT?MISSING:errno==ENOSYS || errno==ENOTSUP?UNSUPPORTED:IO;}
static int open_directory(const char *logical,uintptr_t *out){char path[HX_ESP_VFS_PATH];int root,e=hex_esp32_vfs_path(logical,path,&root);if(e<0)return e;VfsDirectory *slot=NULL;for(int i=0;i<4;i++)if(!cursors[i].cursor){slot=&cursors[i];break;}if(!slot)return LIMIT;DIR *cursor=opendir(path);if(!cursor)return error();e=hex_esp32_vfs_cursor_change(1);if(e<0){closedir(cursor);return e;}slot->cursor=cursor;strcpy(slot->path,path);*out=(uintptr_t)slot;return 0;}
static int next_directory(uintptr_t native,char *name,int capacity,int *kind){VfsDirectory *slot=(VfsDirectory*)native;if(!slot || !slot->cursor || capacity<256)return ARG;for(;;){errno=0;struct dirent *entry=readdir(slot->cursor);if(!entry)return errno?error():0;const char *p=entry->d_name;if(p[0]=='.' && (!p[1] || (p[1]=='.' && !p[2])))continue;size_t count=0;while(count<256 && p[count]){unsigned char c=(unsigned char)p[count];if(c<32 || c>126 || c=='/' || c=='\\' || c==':')return UNSUPPORTED;count++;}if(!count || count>255)return LIMIT;size_t base=strlen(slot->path);if(base+1+count>=HX_ESP_VFS_PATH)return LIMIT;char path[HX_ESP_VFS_PATH];memcpy(path,slot->path,base);path[base]='/';memcpy(path+base+1,p,count+1);struct stat info;if(stat(path,&info)<0)return error();*kind=S_ISDIR(info.st_mode)?1:0;memcpy(name,p,count+1);return (int)count;}}
static int close_directory(uintptr_t native){VfsDirectory *slot=(VfsDirectory*)native;if(!slot || !slot->cursor)return ARG;DIR *cursor=slot->cursor;slot->cursor=NULL;slot->path[0]=0;int e=closedir(cursor)<0?error():0;int released=hex_esp32_vfs_cursor_change(-1);return e<0?e:released<0?released:0;}
static int create_directory(const char *logical){if(hex_esp32_vfs_cursor_change(0)>0)return BUSY;char path[HX_ESP_VFS_PATH];int root,e=hex_esp32_vfs_path(logical,path,&root);if(e<0)return e;char saved=path[root];path[root]=0;struct stat info;if(stat(path,&info)<0)return error();if(!S_ISDIR(info.st_mode))return IO;path[root]=saved;if(!saved)return 0;
 for(size_t i=(size_t)root+1;;i++)if(!path[i] || path[i]=='/'){char separator=path[i];path[i]=0;if(stat(path,&info)==0){if(!S_ISDIR(info.st_mode))return IO;}else{if(errno!=ENOENT)return error();if(mkdir(path,0777)<0)return error();}path[i]=separator;if(!separator)break;}return 0;
}
static int remove_directory(const char *logical){if(hex_esp32_vfs_cursor_change(0)>0)return BUSY;char path[HX_ESP_VFS_PATH];int root,e=hex_esp32_vfs_path(logical,path,&root);if(e<0)return e;if((int)strlen(path)==root)return BUSY;if((e=hex_esp32_vfs_busy(path,1))<0)return e;struct stat info;if(stat(path,&info)<0)return error();if(!S_ISDIR(info.st_mode))return IO;return rmdir(path)<0?error():0;}
static int move_path(const char *source,const char *target,int directory){if(hex_esp32_vfs_cursor_change(0)>0)return BUSY;char a=source[0],b=target[0];if(a>='a' && a<='z')a-=32;if(b>='a' && b<='z')b-=32;if(a!=b)return UNSUPPORTED;char from[HX_ESP_VFS_PATH],to[HX_ESP_VFS_PATH];int sr,tr,e=hex_esp32_vfs_path(source,from,&sr);if(e<0)return e;e=hex_esp32_vfs_path(target,to,&tr);if(e<0)return e;if((int)strlen(from)==sr || (int)strlen(to)==tr)return BUSY;if((e=hex_esp32_vfs_busy(from,directory))<0 || (e=hex_esp32_vfs_busy(to,1))<0)return e;struct stat info;if(stat(from,&info)<0)return error();if((S_ISDIR(info.st_mode)?1:0)!=directory)return IO;if(stat(to,&info)==0)return IO;if(errno!=ENOENT)return error();return rename(from,to)<0?error():0;}
int hex_esp32_directories_init(void){for(int i=0;i<4;i++)if(cursors[i].cursor)return BUSY;const HexDirectoryOps ops={open_directory,next_directory,close_directory,create_directory,remove_directory,move_path};return hex_directories_init(1,&ops);}
