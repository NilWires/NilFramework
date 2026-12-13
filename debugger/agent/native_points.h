#ifndef HA_USB_NATIVE_POINTS_H
#define HA_USB_NATIVE_POINTS_H
/* Explicit statement boundaries only. Never instrument the agent, transport,
 * IRQ handlers or code that must run while the application is stopped. */
#if defined(HA_USB_NATIVE_DEBUG)
#include "usb_debug.h"
#if !defined(__arm__) || !defined(__thumb__)
#error Native USB debug points currently require ARM Thumb
#endif
#define HA_USB_NATIVE_POINT(tag) do { \
    extern const char tag; \
    static const HaUsbNativePoint ha_record_##tag \
        __attribute__((used, section("ha_usb_native_points"), aligned(4))) = { \
            {(uint32_t)(uintptr_t)&tag, __LINE__, (uint32_t)(uintptr_t)__func__}, \
            __FILE__, __func__ }; \
    __asm__ volatile(".global " #tag "\n" #tag ":\nbl ha_usb_debug_point" \
                     : : : "lr", "cc", "memory"); \
} while (0)
#else
#define HA_USB_NATIVE_POINT(tag) ((void)0)
#endif
#endif
