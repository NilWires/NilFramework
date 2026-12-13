#include "usb_debug.h"
#include "pico/stdlib.h"
#include "pico/stdio_usb.h"
#include "pico/stdio/driver.h"
static void (*raw_write)(const char *,int);
static int raw_busy;
static void console_write(const char *data,int n) {
    if(raw_busy)return;
    if(ha_usb_debug_attached()) {if(ha_usb_can_stop())ha_usb_debug_console(data,(size_t)n);}
    else raw_write(data,n);
}
void ha_usb_debug_init(void) {raw_write=stdio_usb.out_chars;stdio_usb.out_chars=console_write;}
int ha_usb_read(void) {char c;return stdio_usb.in_chars(&c,1)==1?(unsigned char)c:-1;}
void ha_usb_write(const char *data,size_t n) {raw_busy=1;raw_write(data,(int)n);raw_busy=0;}
int ha_usb_connected(void) {return stdio_usb_connected();}
int ha_usb_can_stop(void) {
    uint32_t primask,basepri,ipsr;
    __asm volatile("mrs %0, primask":"=r"(primask));
    __asm volatile("mrs %0, basepri":"=r"(basepri));
    __asm volatile("mrs %0, ipsr":"=r"(ipsr));
    return !primask&&!basepri&&!ipsr&&get_core_num()==0;
}
void ha_usb_idle(void) {tight_loop_contents();}
