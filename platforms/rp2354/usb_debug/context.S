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
    vpush {s0-s31}
    sub sp,sp,#8
    vmrs r3,fpscr
    str r3,[sp]
    mov r3,sp
    bl ha_usb_debug_poll_saved
    ldr r3,[sp]
    vmsr fpscr,r3
    add sp,sp,#8
    vpop {s0-s31}
    pop.w {r0-r12,pc}
.size ha_usb_debug_point,.-ha_usb_debug_point
