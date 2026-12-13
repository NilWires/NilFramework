#include "nilframework_files.h"
#include "nilframework_runtime.h"
static size_t text_length(const char *p){size_t n=0;while(p[n])n++;return n;}
static int text_equal(const char *a,const char *b){while(*a && *a==*b){a++;b++;}return *a==*b;}
static int contains(const char *p,char c){while(*p){if(*p++==c)return 1;}return 0;}
static int dots(const char *p){while(*p){if(p[0]=='.' && p[1]=='.')return 1;p++;}return 0;}
static void text_copy(char *d,const char *s){do{*d++=*s;}while(*s++);}
static void bytes_copy(uint8_t *d,const uint8_t *s,size_t n){for(size_t i=0;i<n;i++)d[i]=s[i];}
static void bytes_zero(uint8_t *d,int value,size_t n){(void)value;for(size_t i=0;i<n;i++)d[i]=0;}

#include <limits.h>
#include <stdalign.h>
enum { ARG=-2,BUSY=-3,IO=-8,LIMIT=-9,MISSING=-13 };
typedef struct {char path[256];uint8_t data[2048];int length,attrs;} Node;
typedef struct {Node *node;int position,access,share,used;} Open;
static Node files[8];static Open handles[8];static int fault,initialized;
void file_model_fault(int n){fault=n;}
int32_t hex_thread_sleep_ms(int32_t ms){return ms>=0?0:-2;}
static int valid(const char *p){return text_length(p)>=3 && p[0]>='D' && p[0]<='I' && p[1]==':' && p[2]=='\\' && !dots(p) && !contains(p+3,'\\') && !contains(p+3,'/');}
static Node *find(const char *p){for(int i=0;i<8;i++)if(text_equal(files[i].path,p))return &files[i];return NULL;}
static int open_file(const char *p,int mode,int access,int share,uintptr_t *h){
 if(!valid(p) || text_length(p)==3)return ARG;Node *n=find(p);
 if(n){for(int i=0;i<8;i++)if(handles[i].used && handles[i].node==n && ((access&~handles[i].share) || (handles[i].access&~share)))return BUSY;
  if(mode==1 || ((access&2) && (n->attrs&1)))return IO;
 }else{
  if(mode==3 || mode==5)return MISSING;
  for(int i=0;i<8;i++)if(!files[i].path[0]){n=&files[i];break;}if(!n)return LIMIT;
 }
 Open *o=NULL;for(int i=0;i<8;i++)if(!handles[i].used){o=&handles[i];break;}if(!o)return LIMIT;
 if(!n->path[0]){*n=(Node){0};text_copy(n->path,p);n->attrs=128;}
 if(mode==2 || mode==5)n->length=0;
 *o=(Open){n,mode==6?n->length:0,access,share,1};*h=(uintptr_t)o;return 0;
}
static int close_file(uintptr_t h){Open *o=(Open*)h;o->used=0;if(fault==2){fault=0;return IO;}return 0;}
static int read_file(uintptr_t h,uint8_t *b,int count){Open *o=(Open*)h;if(!(o->access&1))return IO;if(fault==1){fault=0;return count+1;}int n=o->node->length-o->position;if(n<0)n=0;if(n>count)n=count;bytes_copy(b,o->node->data+o->position,(size_t)n);o->position+=n;return n;}
static int write_file(uintptr_t h,const uint8_t *b,int count){Open *o=(Open*)h;if(!(o->access&2))return IO;if(fault==4){fault=0;return 0;}if(fault==3 && count>2)count=2;if(count>2048-o->position)return LIMIT;if(o->position>o->node->length)bytes_zero(o->node->data+o->node->length,0,(size_t)(o->position-o->node->length));bytes_copy(o->node->data+o->position,b,(size_t)count);o->position+=count;if(o->position>o->node->length)o->node->length=o->position;return count;}
static int seek_file(uintptr_t h,int offset,int origin){Open *o=(Open*)h;int start=origin==0?0:origin==1?o->position:o->node->length;if(offset< -start || offset>2048-start)return IO;o->position=start+offset;return o->position;}
static int length_file(uintptr_t h){return ((Open*)h)->node->length;}
static int resize_file(uintptr_t h,int size){Open *o=(Open*)h;if(!(o->access&2) || size>2048)return IO;if(size>o->node->length)bytes_zero(o->node->data+o->node->length,0,(size_t)(size-o->node->length));o->node->length=size;return 0;}
static int flush_file(uintptr_t h){(void)h;return 0;}
static int attr_file(const char *p,int set,int value){if(!valid(p))return ARG;if(text_length(p)==3)return set?IO:16;Node *n=find(p);if(!n)return MISSING;if(set)n->attrs=value;return n->attrs;}
static int remove_file(const char *p){Node *n=find(p);if(!n)return MISSING;if(n->attrs&1)return IO;for(int i=0;i<8;i++)if(handles[i].used && handles[i].node==n)return BUSY;*n=(Node){0};return 0;}
static const HexFileOps ops={open_file,close_file,read_file,write_file,seek_file,length_file,resize_file,flush_file,attr_file,remove_file};
static int contracts(void){
 uint8_t path[]="D:\\native";int count=(int)sizeof(path)-1;uint8_t data[4]={1,2,3,4};
 if(hex_files_init(2,&ops)!=ARG || hex_files_init(1,NULL)!=ARG)return 1;
 int h=hex_file_open(path,count,2,3,0);if(h<=0)return 2;
 if(hex_files_init(1,&ops)!=BUSY || hex_file_open(path,count,3,3,0)!=BUSY)return 3;
 if(hex_file_read(h,data,-1,1)!=ARG || hex_file_write(h,data,INT_MAX,1)!=ARG || hex_file_seek(h,0,3)!=ARG)return 4;
 if(hex_file_write(h,data,0,4)!=4 || hex_file_seek(h,0,0)!=0)return 5;
 fault=1;if(hex_file_read(h,data,0,4)!=IO)return 6;
 fault=2;if(hex_file_close(h)!=IO || hex_file_close(h)!=-4 || hex_file_read(h,data,0,1)!=-4)return 7;
 if(hex_file_delete(path,count)!=0)return 8;
 int tokens[8];for(int i=0;i<8;i++){
  path[3]=(uint8_t)('a'+i);tokens[i]=hex_file_open(path,count,2,3,0);if(tokens[i]<=0)return 9;
 }
 if(hex_file_open(path,count,2,3,0)!=LIMIT)return 10;
 for(int i=0;i<8;i++){path[3]=(uint8_t)('a'+i);if(hex_file_close(tokens[i])!=0 || hex_file_delete(path,count)!=0)return 11;}
 if(hex_file_open(path,0,2,3,0)!=ARG || hex_file_open(path,count,7,3,0)!=ARG)return 12;
 return 0;
}
extern int32_t ha_entry(HaContext*);
static HaContext context;alignas(max_align_t)static uint8_t arena[65536];
void abort(void){__builtin_trap();}
int run_files(void){
#ifndef FILE_MODEL_UNAVAILABLE
 if(!initialized){
#ifdef FILE_MODEL_VFS
  if(hex_esp32_files_init("/sd","/usb","/internal")<0)return 1;
  (void)ops;
#else
  if(hex_files_init(1,&ops)<0)return 1;
#endif
  initialized=1;
  if(contracts())return 10;
 }
#else
 (void)ops;(void)initialized;
 (void)contracts;
#endif
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=1;
 for(int j=0;j<3;j++){
  if(ha_entry(&context)!=255 || context.pending_exception)return 3;
  for(int i=0;i<8;i++)if(handles[i].used || files[i].path[0])return 4;
  if(context.roots || context.value_roots || context.handles || context.eh_frames)return 5;
  if(ha_collect(&context)!=HA_OK)return 6;
 }
 return 0;
}
