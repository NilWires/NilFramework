/* Bounded cooperative GDB RSP agent. No allocator, MMIO reads, code patches,
 * register writes or target memory writes. One stopped application core. */
#include "usb_debug.h"
#include <stdbool.h>
#include <string.h>
#define PACKET 1024
#define BREAKS 32
static char input[PACKET+1],output[PACKET+1],last[PACKET+5];
static uint32_t regs[17],floating[33],breaks[BREAKS],break_count;
static const HaUsbPoint *point;
static uint32_t base_sp,base_line,base_method;
static int attached,mode; /* 0 continue, 1 IL, 2 source into, 3 over, 4 out */
static unsigned input_size,checksum,expected,phase;
static const char digits[]="0123456789abcdef";
extern const char *ha_usb_device_identity(void) __attribute__((weak));
/* GNU ld/LLD retain records referenced through these section boundaries.
 * Weak undefined boundaries preserve managed-only images without dummy records. */
extern const HaUsbNativePoint __start_ha_usb_native_points[] __attribute__((weak));
extern const HaUsbNativePoint __stop_ha_usb_native_points[] __attribute__((weak));
static const HaUsbPoint *lookup(uint32_t address) {
    for(uint32_t i=0;i<ha_usb_points_count;i++)
        if(ha_usb_points[i].address==address)return ha_usb_points+i;
    if(__start_ha_usb_native_points && __stop_ha_usb_native_points)
        for(const HaUsbNativePoint *p=__start_ha_usb_native_points;p<__stop_ha_usb_native_points;p++)
            if(p->point.address==address)return &p->point;
    return NULL;
}
static int hex(char c) { return c>='0'&&c<='9'?c-'0':c>='a'&&c<='f'?c-'a'+10:c>='A'&&c<='F'?c-'A'+10:-1; }
static int number(const char **s,uint32_t *v) {
    int n=0,h;*v=0;while((h=hex(**s))>=0) { if(n++>=8) return 0;*v=(*v<<4)|(uint32_t)h;++*s; }return n!=0;
}
static void encode(char *dest,const void *data,size_t n) {
    const unsigned char *p=data;for(size_t i=0;i<n;i++){dest[i*2]=digits[p[i]>>4];dest[i*2+1]=digits[p[i]&15];}dest[n*2]=0;
}
static void send_packet(const char *data) {
    size_t n=strlen(data);if(n>PACKET) return;unsigned sum=0;
    last[0]='$';for(size_t i=0;i<n;i++){last[i+1]=data[i];sum+=(unsigned char)data[i];}
    last[n+1]='#';last[n+2]=digits[(sum>>4)&15];last[n+3]=digits[sum&15];last[n+4]=0;
    ha_usb_write(last,n+4);
}
static void reset(void) { attached=0;mode=0;break_count=0;phase=0;input_size=0; }
int ha_usb_debug_attached(void) { return attached; }
void ha_usb_debug_console(const char *data,size_t n) {
    while(n){size_t count=n>200?200:n;output[0]='O';encode(output+1,data,count);send_packet(output);data+=count;n-=count;}
}
static const char xml[]=
"<?xml version=\"1.0\"?><!DOCTYPE target SYSTEM \"gdb-target.dtd\"><target><architecture>arm</architecture>"
"<feature name=\"org.gnu.gdb.arm.m-profile\">"
"<reg name=\"r0\" bitsize=\"32\" regnum=\"0\"/><reg name=\"r1\" bitsize=\"32\"/>"
"<reg name=\"r2\" bitsize=\"32\"/><reg name=\"r3\" bitsize=\"32\"/><reg name=\"r4\" bitsize=\"32\"/>"
"<reg name=\"r5\" bitsize=\"32\"/><reg name=\"r6\" bitsize=\"32\"/><reg name=\"r7\" bitsize=\"32\"/>"
"<reg name=\"r8\" bitsize=\"32\"/><reg name=\"r9\" bitsize=\"32\"/><reg name=\"r10\" bitsize=\"32\"/>"
"<reg name=\"r11\" bitsize=\"32\"/><reg name=\"r12\" bitsize=\"32\"/>"
"<reg name=\"sp\" bitsize=\"32\" type=\"data_ptr\"/><reg name=\"lr\" bitsize=\"32\" type=\"code_ptr\"/>"
"<reg name=\"pc\" bitsize=\"32\" type=\"code_ptr\"/><reg name=\"xpsr\" bitsize=\"32\"/></feature>"
"<feature name=\"org.gnu.gdb.arm.vfp\">"
"<reg name=\"d0\" bitsize=\"64\"/><reg name=\"d1\" bitsize=\"64\"/><reg name=\"d2\" bitsize=\"64\"/>"
"<reg name=\"d3\" bitsize=\"64\"/><reg name=\"d4\" bitsize=\"64\"/><reg name=\"d5\" bitsize=\"64\"/>"
"<reg name=\"d6\" bitsize=\"64\"/><reg name=\"d7\" bitsize=\"64\"/><reg name=\"d8\" bitsize=\"64\"/>"
"<reg name=\"d9\" bitsize=\"64\"/><reg name=\"d10\" bitsize=\"64\"/><reg name=\"d11\" bitsize=\"64\"/>"
"<reg name=\"d12\" bitsize=\"64\"/><reg name=\"d13\" bitsize=\"64\"/><reg name=\"d14\" bitsize=\"64\"/>"
"<reg name=\"d15\" bitsize=\"64\"/><reg name=\"fpscr\" bitsize=\"32\"/></feature></target>";
/* A platform may narrow or move the readable windows and offer a restart into
 * its loader; the defaults are the RP2350 XIP Flash and SRAM windows. */
extern int ha_usb_readable(uint32_t address,uint32_t count) __attribute__((weak));
extern void ha_usb_enter_loader(void) __attribute__((weak));
static bool readable(uint32_t a,uint32_t n) {
    if(n>PACKET/2 || a+n<a) return false;
    if(ha_usb_readable) return ha_usb_readable(a,n)!=0;
    return (a>=0x10000000u && a+n<=0x10200000u)||(a>=0x20000000u && a+n<=0x20082000u);
}
static int request(const char *s) {
    output[0]=0;
    if(!strcmp(s,"qNilFrameworkInfo")) {
        const char *info=ha_usb_device_identity?ha_usb_device_identity():"{}";size_t n=strlen(info);
        if(n>(PACKET-1)/2)strcpy(output,"E01");
        else {for(size_t i=0;i<n;i++){output[i*2]=digits[(unsigned char)info[i]>>4];output[i*2+1]=digits[(unsigned char)info[i]&15];}output[n*2]=0;}
    }
    else if(!strcmp(s,"?")) strcpy(output,"T05thread:1;");
    else if(!strncmp(s,"qSupported",10)) strcpy(output,"PacketSize=400;qXfer:features:read+");
    else if(!strncmp(s,"qXfer:features:read:target.xml:",31)) {
        const char *p=s+31;uint32_t offset,n;
        if(!number(&p,&offset)||*p++!=','||!number(&p,&n)||*p||offset>strlen(xml)) strcpy(output,"E01");
        else {size_t remain=strlen(xml)-offset;if(n>PACKET-1)n=PACKET-1;if(n>remain)n=(uint32_t)remain;
            output[0]=n==remain?'l':'m';memcpy(output+1,xml+offset,n);output[n+1]=0;}
    }
    else if(!strcmp(s,"qAttached")) strcpy(output,"1");
    else if(!strcmp(s,"qC")) strcpy(output,"QC1");
    else if(!strcmp(s,"qfThreadInfo")) strcpy(output,"m1");
    else if(!strcmp(s,"qsThreadInfo")) strcpy(output,"l");
    else if(!strncmp(s,"qThreadExtraInfo",16)) encode(output,"C#/C USB safe points",20);
    else if(s[0]=='H'||s[0]=='T'||!strncmp(s,"qSymbol",7)||!strcmp(s,"!")) strcpy(output,"OK");
    else if(!strcmp(s,"g")) { encode(output,regs,sizeof(regs));encode(output+sizeof(regs)*2,floating,sizeof(floating)); }
    else if(s[0]=='p') {
        const char *p=s+1;uint32_t i;
        if(!number(&p,&i)||*p) strcpy(output,"E01");
        else if(i<17) encode(output,regs+i,4);
        else if(i<33) encode(output,floating+(i-17)*2,8);
        else if(i==33) encode(output,floating+32,4);
        else strcpy(output,"E01");
    }
    else if(s[0]=='m') {
        const char *p=s+1;uint32_t a,n;
        if(!number(&p,&a)||*p++!=','||!number(&p,&n)||*p||!readable(a,n)) strcpy(output,"E01");
        else encode(output,(const void *)(uintptr_t)a,n);
    }
    else if((s[0]=='Z'||s[0]=='z')&&(s[1]=='0'||s[1]=='1')&&s[2]==',') {
        const char *p=s+3;uint32_t a,n;
        if(!number(&p,&a)||*p++!=','||!number(&p,&n)||*p||(n!=2&&n!=4)) strcpy(output,"E01");
        else {
            if(!lookup(a)) strcpy(output,"E01");
            else {uint32_t i;for(i=0;i<break_count;i++) if(breaks[i]==a)break;
                if(s[0]=='Z'&&i==break_count) {if(break_count==BREAKS){strcpy(output,"E22");goto done;}breaks[break_count++]=a;}
                if(s[0]=='z'&&i<break_count)breaks[i]=breaks[--break_count];
                strcpy(output,"OK");}
        }
    }
    else if(!strncmp(s,"qRcmd,",6)) {
        char command[32];size_t n=strlen(s+6);bool valid=n<sizeof(command)*2&&!(n&1);
        for(size_t i=0;valid&&i<n/2;i++){int a=hex(s[6+i*2]),b=hex(s[7+i*2]);if(a<0||b<0)valid=false;else command[i]=(char)(a*16+b);}
        if(!valid) strcpy(output,"E01");
        else {command[n/2]=0;
            if(!strcmp(command,"ha-step"))mode=2;
            else if(!strcmp(command,"ha-next"))mode=3;
            else if(!strcmp(command,"ha-finish"))mode=4;
            else if(!strcmp(command,"ha-info"))mode=0;
            else if(!strcmp(command,"ha-loader")&&ha_usb_enter_loader){send_packet("OK");ha_usb_enter_loader();return 0;}
            else {strcpy(output,"E01");goto done;}
            base_sp=regs[13];base_line=point->line;base_method=point->method;strcpy(output,"OK");}
    }
    else if(!strcmp(s,"vCont?")) strcpy(output,"vCont;c;s");
    else if(!strcmp(s,"c")||!strcmp(s,"vCont;c")||!strcmp(s,"vCont;c:1")) return 1;
    else if(!strcmp(s,"s")||!strcmp(s,"vCont;s")||!strcmp(s,"vCont;s:1")) {mode=1;return 1;}
    else if(!strcmp(s,"D")||!strcmp(s,"D;1")||!strcmp(s,"k")) {send_packet("OK");reset();return 1;}
    else if(s[0]=='M'||s[0]=='X'||s[0]=='P'||s[0]=='G') strcpy(output,"E22");
done:
    send_packet(output);return 0;
}
/* Parser runs at safe points and while stopped; a malformed/oversized packet
 * cannot access memory. Continue has no response until the next stop. */
static int receive(int c) {
    if(c==3) {phase=0;input_size=0;mode=0;send_packet("T02thread:1;");return 0;}
    if(phase==0) {
        if(c=='$'){phase=1;input_size=0;checksum=0;attached=1;}
        else if(c=='-'&&last[0])ha_usb_write(last,strlen(last));
    } else if(phase==1) {
        if(c=='#')phase=2;
        else if(input_size>=PACKET){phase=0;ha_usb_write("-",1);}
        else {input[input_size++]=(char)c;checksum+=(unsigned char)c;}
    } else if(phase==2) {int h=hex((char)c);if(h<0){phase=0;ha_usb_write("-",1);}else{expected=(unsigned)h<<4;phase=3;}}
    else {int h=hex((char)c);phase=0;if(h<0||(expected|(unsigned)h)!=(checksum&255)){ha_usb_write("-",1);return 0;}
        input[input_size]=0;ha_usb_write("+",1);return request(input);}
    return 0;
}
void ha_usb_debug_poll_saved(const uint32_t *core,uint32_t sp,uint32_t xpsr,const uint32_t *fp) {
    if(!ha_usb_can_stop())return;
    if(!ha_usb_connected()){if(attached)reset();return;}
    int c=ha_usb_read();
    while(c>=0&&phase==0&&c!='$'&&c!=3) {c=ha_usb_read();}
    /* With no packet, breakpoints or step request, the saved frame is not
     * needed. Keep normal execution independent of the debug table size. */
    if(c<0&&phase==0&&!break_count&&!mode)return;
    uint32_t pc=(core[13]&~1u)-4;point=lookup(pc);
    if(!point)return;
    bool hit=false;for(uint32_t i=0;i<break_count;i++)if(breaks[i]==pc){hit=true;break;}
    bool changed=point->line!=base_line||point->method!=base_method;
    bool step=mode==1 || (mode==2&&changed) || (mode==3&&sp>=base_sp&&changed) || (mode==4&&sp>base_sp);
    if(c<0&&!hit&&!step)return;
    memcpy(regs,core,13*4);regs[13]=sp;regs[14]=core[13];regs[15]=pc;regs[16]=xpsr;
    memcpy(floating,fp+2,32*4);floating[32]=fp[0];
    if((hit||step)&&c!=3){mode=0;send_packet("T05thread:1;");}
    /* A packet or Ctrl-C freezes the mutator before parsing its request. */
    while(ha_usb_connected()) {
        if(c>=0&&receive(c))return;
        c=ha_usb_read();if(c<0)ha_usb_idle();
    }
    reset();
}
