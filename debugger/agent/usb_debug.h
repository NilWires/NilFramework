#ifndef HA_USB_DEBUG_H
#define HA_USB_DEBUG_H
#include <stdint.h>
#include <stddef.h>
typedef struct HaUsbPoint { uint32_t address,line,method; } HaUsbPoint;
typedef struct HaUsbNativePoint { HaUsbPoint point; const char *file,*function; } HaUsbNativePoint;
extern const HaUsbPoint ha_usb_points[];
extern const uint32_t ha_usb_points_count;
/* Platform transport: nonblocking read, complete write, connection state. */
int ha_usb_read(void);
void ha_usb_write(const char *,size_t);
int ha_usb_connected(void);
int ha_usb_can_stop(void);
void ha_usb_idle(void);
void ha_usb_debug_init(void);
void ha_usb_debug_point(void);
void ha_usb_debug_poll_saved(const uint32_t *core,uint32_t sp,uint32_t xpsr,const uint32_t *fp);
int ha_usb_debug_attached(void);
void ha_usb_debug_console(const char *,size_t);
#endif
