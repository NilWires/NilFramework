/* Include the production parser, observing table access without modifying it. */
#include "usb_debug.h"
const HaUsbPoint ha_usb_points[]={{0x1000,1,1}};
const uint32_t ha_usb_points_count=1;
static unsigned reads,connections;
static int input_byte;
static const HaUsbPoint *observed_points(void) { reads++; return ha_usb_points; }
#define ha_usb_points observed_points()
#include "agent.c"
#undef ha_usb_points
size_t strlen(const char *text) {size_t n=0;while(text[n])n++;return n;}
int ha_usb_read(void) { int c=input_byte; input_byte=-1; return c; }
void ha_usb_write(const char *text,size_t n) { (void)text;(void)n; }
int ha_usb_connected(void) { return ++connections==1; }
int ha_usb_can_stop(void) { return 1; }
void ha_usb_idle(void) { }
int check_idle(int scenario) {
    reset();reads=connections=0;input_byte=-1;
    if(scenario==1) {break_count=1;breaks[0]=0x1000;}
    if(scenario==2) mode=2;
    if(scenario==3) input_byte='$';
    uint32_t core[14]={0},fp[34]={0};core[13]=0x1005;
    ha_usb_debug_poll_saved(core,0x20001000,0,fp);
    return (int)reads;
}
