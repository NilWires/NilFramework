#ifndef NILFRAMEWORK_IRQ_QUEUE_H
#define NILFRAMEWORK_IRQ_QUEUE_H
#include <stdint.h>
#include <limits.h>
/* Caller serializes access (core-0 interrupt masking on Pico). POD only, no GC. */
enum { HEX_IRQ_CAPACITY=32, HEX_IRQ_PINS=48 };
typedef struct HexIrqEvent { int32_t pin,edge,generation; int64_t timestamp; } HexIrqEvent;
typedef struct HexIrqQueue { HexIrqEvent events[HEX_IRQ_CAPACITY]; int32_t mask[HEX_IRQ_PINS],generation[HEX_IRQ_PINS],next,head,count,dropped; } HexIrqQueue;
static inline int32_t hex_irq_configure(HexIrqQueue *q,int32_t pin,int32_t mask) {
    if(pin<0 || pin>=HEX_IRQ_PINS || mask<0 || mask>3) return -1;
    if(!mask) { q->mask[pin]=0; q->generation[pin]=0; return q->next ? q->next : 1; }
    if(q->next==INT_MAX) return -1;
    q->mask[pin]=mask; q->generation[pin]=++q->next; return q->next;
}
static inline void hex_irq_push_at(HexIrqQueue *q,int32_t pin,int32_t edge,int64_t timestamp) {
    if(pin<0 || pin>=HEX_IRQ_PINS || !(q->mask[pin]&edge)) return;
    if(q->count==HEX_IRQ_CAPACITY) { if(q->dropped<INT_MAX) q->dropped++; return; }
    q->events[(q->head+q->count)%HEX_IRQ_CAPACITY]=(HexIrqEvent){pin,edge,q->generation[pin],timestamp}; q->count++;
}
static inline void hex_irq_push(HexIrqQueue *q,int32_t pin,int32_t edge) { hex_irq_push_at(q,pin,edge,0); }
static inline int32_t hex_irq_poll_timed(HexIrqQueue *q,int32_t *pin,int32_t *edge,int32_t *generation,int64_t *timestamp) {
    while(q->count) { HexIrqEvent e=q->events[q->head]; q->head=(q->head+1)%HEX_IRQ_CAPACITY; q->count--;
        if(q->mask[e.pin] && q->generation[e.pin]==e.generation) { *pin=e.pin; *edge=e.edge; *generation=e.generation; *timestamp=e.timestamp; return 1; }
    } return 0;
}
static inline int32_t hex_irq_poll(HexIrqQueue *q,int32_t *pin,int32_t *edge,int32_t *generation) { int64_t timestamp; return hex_irq_poll_timed(q,pin,edge,generation,&timestamp); }
#endif
