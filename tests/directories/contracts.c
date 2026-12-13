#include "nilframework_directories.h"
#include <stddef.h>
#define CHECK(x) do{if(!(x))return __LINE__;}while(0)
typedef struct {int used,position;} Peer;static Peer peers[4];static int fault,live,next_calls,mutations,initialized;
static int equal(const char *a,const char *b){while(*a && *a==*b){a++;b++;}return *a==*b;}
static int open_dir(const char *path,uintptr_t *out){if(!equal(path,"D:\\root"))return -13;if(fault==1){fault=0;return -8;}for(int i=0;i<4;i++)if(!peers[i].used){peers[i]=(Peer){1,0};live++;*out=(uintptr_t)&peers[i];if(fault==2 || fault==3){if(fault==2)fault=0;return -8;}return 0;}return -9;}
static int next_dir(uintptr_t cursor,char *name,int capacity,int *kind){Peer *p=(Peer*)cursor;next_calls++;if(!p->used || capacity!=256)return -8;*kind=0;int f=fault;fault=0;
 if(f==4)return -8;if(f==5)return 300;if(f==6){name[0]='x';*kind=2;return 1;}if(f==7){name[0]=name[1]='.';return 2;}if(f==8){name[0]='/';return 1;}if(f==9){name[0]=(char)0xC0;name[1]=(char)0x80;return 2;}if(f==10){name[0]='x';name[1]=0;name[2]='y';return 3;}if(f==11){for(int i=0;i<256;i++)name[i]='x';return 255;}
 if(p->position++==0){const char *entry="entry";for(int i=0;i<6;i++)name[i]=entry[i];return 5;}if(p->position==2){const uint8_t entry[]={0xD0,0xBA,0xD0,0xB0,0xD1,0x82,0};for(int i=0;i<7;i++)name[i]=(char)entry[i];*kind=1;return 6;}return 0;
}
static int close_dir(uintptr_t cursor){Peer *p=(Peer*)cursor;if(!p->used)return -8;*p=(Peer){0};live--;if(fault==3 || fault==12){fault=0;return -8;}return 0;}
static int create_dir(const char *path){if(!equal(path,"D:\\root"))return -13;mutations++;return 0;}
static int remove_dir(const char *path){return create_dir(path);}
static int move_dir(const char *from,const char *to,int directory){if(!equal(from,"D:\\root") || !equal(to,"D:\\next") || (directory!=0 && directory!=1))return -2;mutations++;return 0;}
static const uint8_t root[]="D:\\root",target[]="D:\\next";
int run_directory_contracts(void){uint8_t name[256];int32_t kind;HexDirectoryOps ops={open_dir,next_dir,close_dir,create_dir,remove_dir,move_dir};
 if(!initialized){CHECK(hex_directory_open(root,7)==-6);initialized=1;}
 CHECK(hex_directories_init(0,&ops)==-2 && hex_directories_init(1,NULL)==-2);HexDirectoryOps broken=ops;broken.next=NULL;CHECK(hex_directories_init(1,&broken)==-2);CHECK(hex_directories_init(1,&ops)==0);
 CHECK(hex_directory_open(NULL,7)==-2 && hex_directory_open(root,0)==-2 && hex_directory_open(root,256)==-2);const uint8_t bad[]={0xED,0xA0,0x80};CHECK(hex_directory_open(bad,3)==-2);
 int token=hex_directory_open(root,7);CHECK(token>0 && live==1 && hex_directories_init(1,&ops)==-3);ops.next=NULL;CHECK(hex_directory_next(token,name,255,&kind)==-2);CHECK(hex_directory_next(token,name,256,&kind)==5 && kind==0 && name[0]=='e');CHECK(hex_directory_next(token,name,256,&kind)==6 && kind==1 && name[0]==0xD0);CHECK(hex_directory_next(token,name,256,&kind)==0);int calls=next_calls;CHECK(hex_directory_next(token,name,256,&kind)==0 && calls==next_calls);CHECK(hex_directory_close(token)==0 && !live && hex_directory_close(token)==-4 && hex_directory_next(token,name,256,&kind)==-4);ops.next=next_dir;
 int tokens[4];for(int i=0;i<4;i++){tokens[i]=hex_directory_open(root,7);CHECK(tokens[i]>token);}CHECK(hex_directory_open(root,7)==-9);for(int i=0;i<4;i++)CHECK(hex_directory_close(tokens[i])==0);CHECK(!live);
 for(int f=1;f<=3;f++){fault=f;CHECK(hex_directory_open(root,7)==-8 && !live && !fault);}
 for(int f=4;f<=11;f++){token=hex_directory_open(root,7);CHECK(token>0);fault=f;CHECK(hex_directory_next(token,name,256,&kind)<0);calls=next_calls;CHECK(hex_directory_next(token,name,256,&kind)==-8 && next_calls==calls);CHECK(hex_directory_close(token)==0 && !live);}
 token=hex_directory_open(root,7);fault=12;CHECK(hex_directory_close(token)==-8 && !live && hex_directory_close(token)==-4);
 mutations=0;CHECK(hex_directory_create(root,7)==0 && hex_directory_remove(root,7)==0 && hex_directory_move(root,7,target,7,1)==0 && mutations==3);CHECK(hex_directory_move(root,7,target,7,2)==-2 && mutations==3);CHECK(hex_directory_move(root,7,bad,3,0)==-2 && mutations==3);CHECK(hex_directories_init(1,&ops)==0);return live || fault?999:0;
}
