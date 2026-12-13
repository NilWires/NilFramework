#define _POSIX_C_SOURCE 200809L
#include "nilframework_files.h"
#include "nilframework_esp32_vfs_internal.h"
#include <fcntl.h>
#include <unistd.h>
#include <sys/stat.h>
#include <errno.h>
#include <limits.h>
#include <string.h>
/* No implicit mount/format. ASCII, symlink-free FAT/SPIFFS-like VFS roots.
   Share.Write is unsupported. Case-insensitive sharing checks are conservative.
   close always consumes the descriptor, including an I/O error. */
enum { ARG=-2,BUSY=-3,UNSUPPORTED=-6,IO=-8,LIMIT=-9,MISSING=-13 };
typedef struct {int fd,used,access,share;char path[384];} VfsFile;
static VfsFile files[8];static char mounts[3][128];static int directory_cursors;
static int error(void){return errno==ENOENT?MISSING:IO;}
static int equal(const char *a,const char *b){while(*a && *b){char x=*a++,y=*b++;if(x>='a' && x<='z')x-=32;if(y>='a' && y<='z')y-=32;if(x!=y)return 0;}return *a==*b;}
static int resolve(const char *p,char *out){
 if(!p || !p[0] || !p[1] || !p[2])return ARG;char drive=p[0];if(drive>='a' && drive<='z')drive-=32;
 int volume=drive=='D'?0:drive=='E'?1:drive=='I'?2:-1;
 if(volume<0 || p[1]!=':' || (p[2]!='/' && p[2]!='\\'))return ARG;if(!mounts[volume][0])return MISSING;
 size_t n=strlen(mounts[volume]);memcpy(out,mounts[volume],n);const char *tail=p+3;
 while(*tail){
  while(*tail=='/' || *tail=='\\')tail++;if(!*tail)break;const char *begin=tail;
  while(*tail && *tail!='/' && *tail!='\\'){unsigned char c=(unsigned char)*tail;if(c<32 || c>126 || c==':' || c=='*' || c=='?' || c=='"' || c=='<' || c=='>' || c=='|')return UNSUPPORTED;tail++;}
  size_t length=(size_t)(tail-begin);if((length==1 && begin[0]=='.') || (length==2 && begin[0]=='.' && begin[1]=='.'))return ARG;
  if(n+length+1>=384)return LIMIT;out[n++]='/';memcpy(out+n,begin,length);n+=length;
 }out[n]=0;return 0;
}
static int busy(const char *path,int access,int share){for(int i=0;i<8;i++)if(files[i].used && equal(files[i].path,path) && ((access&~files[i].share) || (files[i].access&~share)))return BUSY;return 0;}
static int open_file(const char *name,int mode,int access,int share,uintptr_t *result){
 if(share&2)return UNSUPPORTED;char path[384];int e=resolve(name,path);if(e<0)return e;if((e=busy(path,access,share))<0)return e;
 VfsFile *slot=NULL;for(int i=0;i<8;i++)if(!files[i].used){slot=&files[i];break;}if(!slot)return LIMIT;struct stat st;
 if(stat(path,&st)==0 && (S_ISDIR(st.st_mode) || ((access&2) && !(st.st_mode&(S_IWUSR|S_IWGRP|S_IWOTH)))))return IO;
 int flags=access==1?O_RDONLY:access==2?O_WRONLY:O_RDWR;
 if(mode==1)flags|=O_CREAT|O_EXCL;else if(mode==2)flags|=O_CREAT|O_TRUNC;else if(mode==4 || mode==6)flags|=O_CREAT;else if(mode==5)flags|=O_TRUNC;
 int fd=open(path,flags,0666);if(fd<0)return error();if(fstat(fd,&st)<0 || st.st_size<0 || (uint64_t)st.st_size>INT_MAX){close(fd);return IO;}
 *slot=(VfsFile){.fd=fd,.used=1,.access=access,.share=share};strcpy(slot->path,path);*result=(uintptr_t)slot;return 0;
}
static int close_file(uintptr_t h){VfsFile *s=(VfsFile*)h;int fd=s->fd;s->used=0;return close(fd)<0?IO:0;}
static int read_file(uintptr_t h,uint8_t *p,int count){VfsFile *s=(VfsFile*)h;if(!(s->access&1))return IO;ssize_t n=read(s->fd,p,(size_t)count);return n<0?error():(int)n;}
static int write_file(uintptr_t h,const uint8_t *p,int count){VfsFile *s=(VfsFile*)h;if(!(s->access&2))return IO;off_t at=lseek(s->fd,0,SEEK_CUR);if(at<0 || at>INT_MAX || count>INT_MAX-at)return LIMIT;ssize_t n=write(s->fd,p,(size_t)count);return n<0?error():(int)n;}
static int seek_file(uintptr_t h,int offset,int origin){VfsFile *s=(VfsFile*)h;struct stat st;off_t start=0;
 if(origin==1){start=lseek(s->fd,0,SEEK_CUR);if(start<0)return IO;}else if(origin==2){if(fstat(s->fd,&st)<0)return IO;start=st.st_size;}
 if(start<0 || start>INT_MAX || offset< -start || offset>INT_MAX-start)return IO;off_t target=lseek(s->fd,start+offset,SEEK_SET);return target<0?IO:(int)target;
}
static int length_file(uintptr_t h){struct stat st;if(fstat(((VfsFile*)h)->fd,&st)<0 || st.st_size<0 || (uint64_t)st.st_size>INT_MAX)return IO;return (int)st.st_size;}
static int resize_file(uintptr_t h,int size){VfsFile *s=(VfsFile*)h;if(!(s->access&2))return IO;return ftruncate(s->fd,size)<0?error():0;}
static int flush_file(uintptr_t h){return fsync(((VfsFile*)h)->fd)<0?error():0;}
static int attributes(const char *name,int set,int value){char path[384];int e=resolve(name,path);if(e<0)return e;struct stat st;if(stat(path,&st)<0)return error();
 if(set){if(value!=1 && value!=128)return UNSUPPORTED;if(busy(path,2,0)<0)return BUSY;mode_t mode=st.st_mode;if(value==1)mode&=~(S_IWUSR|S_IWGRP|S_IWOTH);else mode|=S_IWUSR;return chmod(path,mode)<0?error():0;}
 return S_ISDIR(st.st_mode)?16:(st.st_mode&(S_IWUSR|S_IWGRP|S_IWOTH))?128:1;
}
static int remove_file(const char *name){char path[384];int e=resolve(name,path);if(e<0)return e;if(busy(path,3,0)<0)return BUSY;struct stat st;if(stat(path,&st)<0)return error();if(S_ISDIR(st.st_mode) || !(st.st_mode&(S_IWUSR|S_IWGRP|S_IWOTH)))return IO;return unlink(path)<0?error():0;}
int hex_esp32_files_init(const char *d,const char *e,const char *i){
 if(directory_cursors)return BUSY;
 for(int k=0;k<8;k++)if(files[k].used)return BUSY;const char *roots[3]={d,e,i};char candidate[3][128]={{0}};
 for(int k=0;k<3;k++)if(roots[k]){size_t n=strlen(roots[k]);if(n<2 || n>=128 || roots[k][0]!='/' || roots[k][n-1]=='/' || strstr(roots[k],".."))return ARG;
  for(size_t j=0;j<n;j++)if((unsigned char)roots[k][j]<32 || (unsigned char)roots[k][j]>126 || roots[k][j]=='\\')return ARG;strcpy(candidate[k],roots[k]);
  for(int j=0;j<k;j++)if(equal(candidate[j],candidate[k]))return ARG;
 }
 const HexFileOps ops={open_file,close_file,read_file,write_file,seek_file,length_file,resize_file,flush_file,attributes,remove_file};int status=hex_files_init(1,&ops);if(status<0)return status;memcpy(mounts,candidate,sizeof(mounts));return 0;
}
int hex_esp32_vfs_cursor_change(int delta){if(delta< -1 || delta>1)return ARG;if(delta>0 && directory_cursors==4)return LIMIT;if(delta<0 && !directory_cursors)return IO;directory_cursors+=delta;return directory_cursors;}
int hex_esp32_vfs_path(const char *logical,char output[HX_ESP_VFS_PATH],int *root_length){if(!logical || !output || !root_length)return ARG;int e=resolve(logical,output);if(e<0)return e;char drive=logical[0];if(drive>='a' && drive<='z')drive-=32;int index=drive=='D'?0:drive=='E'?1:drive=='I'?2:-1;if(index<0)return ARG;*root_length=(int)strlen(mounts[index]);return 0;}
static int under(const char *path,const char *parent){while(*parent){char a=*path++,b=*parent++;if(a>='a' && a<='z')a-=32;if(b>='a' && b<='z')b-=32;if(a!=b)return 0;}return *path=='/' || !*path;}
int hex_esp32_vfs_busy(const char *resolved,int subtree){if(!resolved || (subtree!=0 && subtree!=1))return ARG;for(int i=0;i<8;i++)if(files[i].used && (subtree?under(files[i].path,resolved):equal(files[i].path,resolved)))return BUSY;return 0;}
