#define _POSIX_C_SOURCE 200809L
/* POSIX calls are an in-memory VFS double; no OS files are opened. */
#include <fcntl.h>
#include <unistd.h>
#include <sys/stat.h>
#include <errno.h>
#include <stdarg.h>
#define FILE_MODEL_VFS 1
#include "model.c"
static int saved_errno;
int *__errno(void){return &saved_errno;}
size_t strlen(const char *p){return text_length(p);}
char *strcpy(char *d,const char *s){text_copy(d,s);return d;}
char *strstr(const char *s,const char *needle){for(;*s;s++){const char *a=s,*b=needle;while(*a && *b && *a==*b){a++;b++;}if(!*b)return (char*)s;}return NULL;}
static int mapped(const char *p,char *out){
 const char *root=NULL;char drive=0;
 if(p[0]=='/' && p[1]=='s' && p[2]=='d' && (!p[3] || p[3]=='/')){root=p+3;drive='D';}
 else if(p[0]=='/' && p[1]=='u' && p[2]=='s' && p[3]=='b' && (!p[4] || p[4]=='/')){root=p+4;drive='E';}
 else if(p[0]=='/' && text_length(p)>=9){root=p+9;drive='I';}
 if(!root){errno=ENOENT;return -1;}out[0]=drive;out[1]=':';out[2]='\\';if(*root=='/')root++;text_copy(out+3,root);return 0;
}
static int result(int n){if(n>=0)return n;errno=n==MISSING?ENOENT:EIO;return -1;}
static Open *fd(int descriptor){return descriptor>=10 && descriptor<18 && handles[descriptor-10].used?&handles[descriptor-10]:NULL;}
int open(const char *path,int flags,...){
 char p[256];if(mapped(path,p)<0)return -1;int mode=(flags&O_EXCL)?1:(flags&O_TRUNC)?((flags&O_CREAT)?2:5):(flags&O_CREAT)?4:3;
 int access=(flags&O_ACCMODE)==O_RDONLY?1:(flags&O_ACCMODE)==O_WRONLY?2:3;
 uintptr_t h=0;int e=open_file(p,mode,access,3,&h);if(e<0)return result(e);return 10+(int)((Open*)h-handles);
}
int close(int descriptor){Open *o=fd(descriptor);return o?result(close_file((uintptr_t)o)):-1;}
_READ_WRITE_RETURN_TYPE read(int descriptor,void *p,size_t count){Open *o=fd(descriptor);return o?result(read_file((uintptr_t)o,p,(int)count)):-1;}
_READ_WRITE_RETURN_TYPE write(int descriptor,const void *p,size_t count){Open *o=fd(descriptor);return o?result(write_file((uintptr_t)o,p,(int)count)):-1;}
off_t lseek(int descriptor,off_t offset,int origin){Open *o=fd(descriptor);return o?result(seek_file((uintptr_t)o,(int)offset,origin)):-1;}
int ftruncate(int descriptor,off_t length){Open *o=fd(descriptor);return o?result(resize_file((uintptr_t)o,(int)length)):-1;}
int fsync(int descriptor){Open *o=fd(descriptor);return o?result(flush_file((uintptr_t)o)):-1;}
static void info(Node *n,struct stat *st){*st=(struct stat){0};st->st_size=n->length;st->st_mode=S_IFREG|S_IRUSR|((n->attrs&1)?0:S_IWUSR);}
int fstat(int descriptor,struct stat *st){Open *o=fd(descriptor);if(!o)return -1;info(o->node,st);return 0;}
int stat(const char *path,struct stat *st){char p[256];if(mapped(path,p)<0)return -1;if(text_length(p)==3){*st=(struct stat){0};st->st_mode=S_IFDIR|S_IRUSR|S_IWUSR;return 0;}Node *n=find(p);if(!n){errno=ENOENT;return -1;}info(n,st);return 0;}
int chmod(const char *path,mode_t mode){char p[256];if(mapped(path,p)<0)return -1;Node *n=find(p);if(!n){errno=ENOENT;return -1;}n->attrs=(mode&(S_IWUSR|S_IWGRP|S_IWOTH))?128:1;return 0;}
int unlink(const char *path){char p[256];if(mapped(path,p)<0)return -1;return result(remove_file(p));}
