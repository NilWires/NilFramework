#include "nilframework_directories.h"
#include "nilframework_files.h"
#include "nilframework_runtime.h"
#include <stdalign.h>
typedef struct {char path[256];int used,directory,length;uint8_t data[2048];} Node;static Node nodes[32];
typedef struct {char path[256];int used,index;} Peer;static Peer peers[4];static int fault,live,large;
static size_t length(const char *p){size_t n=0;while(p[n])n++;return n;}static int equal(const char *a,const char *b){while(*a && *a==*b){a++;b++;}return *a==*b;}static void copy(char *a,const char *b){do{*a++=*b;}while(*b++);}
static int child(const char *path,const char *parent){size_t n=length(parent);for(size_t i=0;i<n;i++)if(path[i]!=parent[i])return -1;if(n && parent[n-1]=='\\')return path[n]?((int)n):-1;return path[n]=='\\' && path[n+1]?(int)n+1:-1;}
static Node *find(const char *path){for(int i=0;i<32;i++)if(nodes[i].used && equal(nodes[i].path,path))return &nodes[i];return NULL;}
static int add(const char *path,int directory){Node *node=find(path);if(node)return node->directory==directory?0:-8;for(int i=0;i<32;i++)if(!nodes[i].used){nodes[i].used=1;nodes[i].directory=directory;copy(nodes[i].path,path);return 0;}return -9;}
void directory_model_fault(int value){fault=value;}int directory_model_live(void){return live;}
static HaContext context;alignas(max_align_t)static uint8_t arena[131072];static HaHandle handles[128];static HaType types[128];static unsigned handle_count;
static void pressure(void){if(handle_count || ha_collect(&context)!=HA_OK)__builtin_trap();for(unsigned i=0;i<128;i++){HaHeapStats stats;if(ha_heap_stats(&context,&stats)!=HA_OK)__builtin_trap();size_t bytes=stats.largest_free_payload_bytes;if(bytes<sizeof(HaObject))return;types[i]=(HaType){HA_RUNTIME_ABI,(uint32_t)bytes,0,0,HA_TYPE_FIXED,0,0};HaObject *o=ha_alloc(&context,&types[i]);if(!o || ha_handle_acquire(&context,&handles[i],o)!=HA_OK)__builtin_trap();handle_count++;}__builtin_trap();}
void directory_model_unpressure(void){while(handle_count)if(ha_handle_release(&context,&handles[--handle_count])!=HA_OK)__builtin_trap();if(ha_collect(&context)!=HA_OK)__builtin_trap();}
static int open_dir(const char *path,uintptr_t *out){Node *node=find(path);if(!node)return -13;if(!node->directory)return -8;for(int i=0;i<4;i++)if(!peers[i].used){peers[i]=(Peer){.used=1};copy(peers[i].path,path);live++;*out=(uintptr_t)&peers[i];if(fault==4){fault=0;return -8;}return 0;}return -9;}
static int next_dir(uintptr_t native,char *name,int capacity,int *kind){Peer *peer=(Peer*)native;if(!peer->used || capacity!=256)return -8;if(fault==2){fault=0;return -8;}if(fault==3){fault=0;large=1;}if(fault==5){fault=0;pressure();}
 if(large){if(peer->index==300)return 0;int index=peer->index++;name[0]='f';name[1]=(char)('0'+index/100);name[2]=(char)('0'+index/10%10);name[3]=(char)('0'+index%10);name[4]=0;*kind=0;return 4;}
 while(peer->index<32){Node *node=&nodes[peer->index++];if(!node->used)continue;int start=child(node->path,peer->path);if(start<0)continue;const char *entry=node->path+start;int nested=0;for(int j=0;entry[j];j++)if(entry[j]=='\\')nested=1;if(nested)continue;copy(name,entry);*kind=node->directory;return (int)length(entry);}return 0;
}
static int close_dir(uintptr_t native){Peer *peer=(Peer*)native;if(!peer->used)return -8;*peer=(Peer){0};live--;large=0;return 0;}
static int create_dir(const char *path){if(fault==1){fault=0;return -8;}if(length(path)>255 || path[0]!='D' || path[1]!=':' || path[2]!='\\')return -2;char parent[256];copy(parent,path);for(int i=3;;i++){if(!parent[i] || parent[i]=='\\'){char saved=parent[i];parent[i]=0;int e=add(parent,1);parent[i]=saved;if(e<0)return e;if(!saved)break;}}return 0;}
static int remove_dir(const char *path){Node *node=find(path);if(!node)return -13;if(!node->directory)return -8;for(int i=0;i<32;i++)if(nodes[i].used && child(nodes[i].path,path)>=0)return -8;node->used=0;return 0;}
static int move_path(const char *from,const char *to,int directory){if(fault==1){fault=0;return -8;}Node *node=find(from);if(!node)return -13;if(find(to) || node->directory!=directory || live)return -8;size_t n=length(from),m=length(to);for(int i=0;i<32;i++)if(nodes[i].used && (equal(nodes[i].path,from) || child(nodes[i].path,from)>=0)){char changed[256];if(m+length(nodes[i].path+n)>255)return -9;copy(changed,to);copy(changed+m,nodes[i].path+n);copy(nodes[i].path,changed);}return 0;}
#ifndef DIRECTORY_VFS_MODEL
static int attributes(const char *path,int set,int value){(void)value;if(set)return -6;Node *node=find(path);return node?(node->directory?16:128):-13;}
static int file_open(const char *path,int mode,int access,int share,uintptr_t *out){(void)path;(void)mode;(void)access;(void)share;(void)out;return -6;}static int file_close(uintptr_t h){(void)h;return -6;}static int file_read(uintptr_t h,uint8_t *b,int n){(void)h;(void)b;(void)n;return -6;}static int file_write(uintptr_t h,const uint8_t *b,int n){(void)h;(void)b;(void)n;return -6;}static int file_seek(uintptr_t h,int p,int o){(void)h;(void)p;(void)o;return -6;}static int file_length(uintptr_t h){(void)h;return -6;}static int file_resize(uintptr_t h,int n){(void)h;(void)n;return -6;}static int file_flush(uintptr_t h){(void)h;return -6;}static int file_remove(const char *p){Node *node=find(p);if(!node)return -13;if(node->directory)return -8;node->used=0;return 0;}
#endif
static int setup(void){if(live || handle_count || fault)return -1;for(int i=0;i<32;i++)nodes[i]=(Node){0};large=0;add("D:\\",1);add("D:\\root",1);add("D:\\root\\a.txt",0);
#ifdef DIRECTORY_VFS_MODEL
 add("D:\\root\\cat.txt",0);
#else
 add("D:\\root\\\xD0\xBA\xD0\xB0\xD1\x82.txt",0);
#endif
 add("D:\\root\\child",1);
#ifdef DIRECTORY_VFS_MODEL
 return hex_esp32_files_init("/sd","/usb","/internal") || hex_esp32_directories_init();
#else
 HexDirectoryOps dirs={open_dir,next_dir,close_dir,create_dir,remove_dir,move_path};HexFileOps files={file_open,file_close,file_read,file_write,file_seek,file_length,file_resize,file_flush,attributes,file_remove};return hex_directories_init(1,&dirs) || hex_files_init(1,&files);
#endif
}
extern int32_t ha_entry(HaContext*);uint16_t task_test_error[128];void abort(void){__builtin_trap();}
#ifndef DIRECTORY_STRESS_GC
#define DIRECTORY_STRESS_GC 1
#endif
#ifndef DIRECTORY_ENTRY_REPEAT
#define DIRECTORY_ENTRY_REPEAT 3
#endif
int run_directories(void){if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1;context.stress_gc=DIRECTORY_STRESS_GC;size_t baseline=0;for(int i=0;i<DIRECTORY_ENTRY_REPEAT;i++){if(setup())return 2;int n=ha_entry(&context);if(context.pending_exception){HaSequence *m=(HaSequence*)ha_exception_message(&context,context.pending_exception);for(int c=0;m && c<m->length && c<127;c++)task_test_error[c]=((uint16_t*)(m+1))[c];return 10000+ha_exception_kind(&context);}if(n!=255)return 1000+n;if(live || fault || handle_count || context.roots || context.value_roots || context.handles || context.eh_frames)return 3;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 4;if(i && baseline!=stats.allocated_payload_bytes)return 5;baseline=stats.allocated_payload_bytes;}context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 6;return 0;}
