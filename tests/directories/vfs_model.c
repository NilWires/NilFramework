#define _POSIX_C_SOURCE 200809L
#include <dirent.h>
#include <sys/stat.h>
#include <fcntl.h>
#include <unistd.h>
#include <stdio.h>
#include <errno.h>
#include <stdarg.h>
/* Real libc declarations, in-memory POSIX boundary. No OS paths are opened. */
#include "model.c"
static int saved_errno;int *__errno(void){return &saved_errno;}
size_t strlen(const char *p){return length(p);}char *strcpy(char *a,const char *b){copy(a,b);return a;}char *strstr(const char *s,const char *n){for(;*s;s++){const char *a=s,*b=n;while(*a && *b && *a==*b){a++;b++;}if(!*b)return (char*)s;}return NULL;}
static int result(int e){if(e>=0)return e;errno=e==-13?ENOENT:e==-6?ENOSYS:EIO;return -1;}
static int mapped(const char *path,char out[256]){
#ifdef DIRECTORY_MODEL_ACCESS
 if(!DIRECTORY_MODEL_ACCESS(path)){errno=ENOENT;return -1;}
#endif
const char *tail=NULL;char drive=0;if(path[0]=='/' && path[1]=='s' && path[2]=='d' && (!path[3] || path[3]=='/')){tail=path+3;drive='D';}else if(path[0]=='/' && path[1]=='u' && path[2]=='s' && path[3]=='b' && (!path[4] || path[4]=='/')){tail=path+4;drive='E';}else if(length(path)>=9 && path[0]=='/' && path[1]=='i'){tail=path+9;drive='I';}if(!tail){errno=ENOENT;return -1;}out[0]=drive;out[1]=':';out[2]='\\';if(*tail=='/')tail++;int i=3;while(*tail){if(i==255){errno=ENAMETOOLONG;return -1;}out[i++]=*tail=='/'?'\\':*tail;tail++;}out[i]=0;return 0;}
DIR *opendir(const char *path){char logical[256];if(mapped(path,logical)<0)return NULL;uintptr_t cursor=0;int e=open_dir(logical,&cursor);if(e<0){if(cursor)close_dir(cursor);result(e);return NULL;}return (DIR*)cursor;}
struct dirent *readdir(DIR *cursor){static struct dirent entries[4];Peer *peer=(Peer*)cursor;ptrdiff_t index=peer-peers;if(index<0 || index>=4){errno=EBADF;return NULL;}struct dirent *entry=&entries[index];*entry=(struct dirent){0};int kind,n=next_dir((uintptr_t)peer,entry->d_name,256,&kind);if(n<=0){if(n<0)result(n);return NULL;}entry->d_type=(uint8_t)(kind?DT_DIR:DT_REG);return entry;}
int closedir(DIR *cursor){int e=close_dir((uintptr_t)cursor);if(fault==12){fault=0;e=-8;}return result(e);}
static void node_info(Node *node,struct stat *info){*info=(struct stat){0};info->st_mode=(node->directory?S_IFDIR:S_IFREG)|S_IRUSR|S_IWUSR;info->st_size=node->length;}
int stat(const char *path,struct stat *info){char logical[256];if(mapped(path,logical)<0)return -1;Node *node=find(logical);if(!node){errno=ENOENT;return -1;}node_info(node,info);return 0;}
int mkdir(const char *path,mode_t mode){(void)mode;char logical[256];if(mapped(path,logical)<0)return -1;return result(create_dir(logical));}
int rmdir(const char *path){char logical[256];if(mapped(path,logical)<0)return -1;return result(remove_dir(logical));}
int rename(const char *from,const char *to){char a[256],b[256];if(mapped(from,a)<0 || mapped(to,b)<0)return -1;Node *node=find(a);if(!node){errno=ENOENT;return -1;}return result(move_path(a,b,node->directory));}
static Node *fds[8];static int positions[8];
int open(const char *path,int flags,...){char logical[256];if(mapped(path,logical)<0)return -1;Node *node=find(logical);if(node && (node->directory || ((flags&O_CREAT) && (flags&O_EXCL)))){errno=EEXIST;return -1;}int slot=-1;for(int i=0;i<8;i++)if(!fds[i]){slot=i;break;}if(slot<0){errno=EMFILE;return -1;}if(!node){if(!(flags&O_CREAT)){errno=ENOENT;return -1;}char parent[256];copy(parent,logical);int end=(int)length(parent);while(end>3 && parent[end-1]!='\\')end--;parent[end==3?3:end-1]=0;Node *dir=find(parent);if(!dir || !dir->directory){errno=ENOENT;return -1;}if(add(logical,0)<0){errno=ENOSPC;return -1;}node=find(logical);}if(flags&O_TRUNC)node->length=0;fds[slot]=node;positions[slot]=0;return 10+slot;}
int close(int fd){if(fd<10 || fd>=18 || !fds[fd-10]){errno=EBADF;return -1;}fds[fd-10]=NULL;return 0;}
int fstat(int fd,struct stat *info){if(fd<10 || fd>=18 || !fds[fd-10]){errno=EBADF;return -1;}node_info(fds[fd-10],info);return 0;}
static int valid_fd(int fd){if(fd<10 || fd>=18 || !fds[fd-10]){errno=EBADF;return -1;}return fd-10;}
_READ_WRITE_RETURN_TYPE read(int fd,void *data,size_t count){int i=valid_fd(fd);if(i<0)return -1;int remaining=fds[i]->length-positions[i];if(remaining<0)remaining=0;if(count>(size_t)remaining)count=(size_t)remaining;for(size_t j=0;j<count;j++)((uint8_t*)data)[j]=fds[i]->data[positions[i]+j];positions[i]+=(int)count;return (_READ_WRITE_RETURN_TYPE)count;}
_READ_WRITE_RETURN_TYPE write(int fd,const void *data,size_t count){int i=valid_fd(fd);if(i<0)return -1;if(count>(size_t)(2048-positions[i])){errno=ENOSPC;return -1;}for(int j=fds[i]->length;j<positions[i];j++)fds[i]->data[j]=0;for(size_t j=0;j<count;j++)fds[i]->data[positions[i]+j]=((const uint8_t*)data)[j];positions[i]+=(int)count;if(positions[i]>fds[i]->length)fds[i]->length=positions[i];return (_READ_WRITE_RETURN_TYPE)count;}
off_t lseek(int fd,off_t offset,int origin){int i=valid_fd(fd);if(i<0)return -1;off_t start=origin==SEEK_SET?0:origin==SEEK_CUR?positions[i]:origin==SEEK_END?fds[i]->length:-1;if(start<0 || offset< -start || offset>2048-start){errno=EINVAL;return -1;}positions[i]=(int)(start+offset);return positions[i];}
int ftruncate(int fd,off_t length_value){int i=valid_fd(fd);if(i<0)return -1;if(length_value<0 || length_value>2048){errno=EINVAL;return -1;}for(int j=fds[i]->length;j<length_value;j++)fds[i]->data[j]=0;fds[i]->length=(int)length_value;return 0;}
int fsync(int fd){return valid_fd(fd)<0?-1:0;}
int chmod(const char *path,mode_t mode){(void)path;(void)mode;errno=ENOSYS;return -1;}
int unlink(const char *path){char logical[256];if(mapped(path,logical)<0)return -1;Node *node=find(logical);if(!node){errno=ENOENT;return -1;}if(node->directory){errno=EISDIR;return -1;}for(int i=0;i<8;i++)if(fds[i]==node){errno=EBUSY;return -1;}node->used=0;return 0;}
int directory_vfs_remount(void){return hex_esp32_files_init("/sd","/usb","/internal");}
