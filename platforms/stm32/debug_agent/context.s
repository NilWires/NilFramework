/* Safe-point entry for the cooperative debug agent on ARMv7-M/ARMv8-M builds
 * without hardware floating point (STM32 firmware is built soft-float, so the
 * FPU is never enabled and its registers must not be touched). */
.syntax unified
.thumb
.section .text.ha_usb_debug_point,"ax",%progbits
.global ha_usb_debug_point
.type ha_usb_debug_point,%function
.thumb_func
ha_usb_debug_point:
    push.w {r0-r12,lr}
    mov r0,sp
    add r1,sp,#56
    mrs r2,xpsr
    ldr r3,=hex_stm32_agent_no_fp
    bl ha_usb_debug_poll_saved
    pop.w {r0-r12,pc}
.size ha_usb_debug_point,.-ha_usb_debug_point
.ltorg
