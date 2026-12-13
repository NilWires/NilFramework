#ifndef NILFRAMEWORK_STORAGE_EVENTS_H
#define NILFRAMEWORK_STORAGE_EVENTS_H
#include "nilframework_native_events.h"
#ifdef __cplusplus
extern "C" {
#endif
/* Separate optional storage queue, copied lock operations, one serialized
   managed consumer. Init requires quiescent producers. BSP posts only after a
   logical removable volume is ready or removed, not merely a card-detect edge.
   Volume indices 0..2 map to D:/E:/F:. Kind 1=inserted, 2=removed.
   No GC pointers, filesystem mounting, formatting or SDK tasks are implied. */
int hex_storage_events_init(uint32_t version,const HexNativeEventOps *);
int32_t hex_storage_event_open(void);
int32_t hex_storage_event_close(int32_t token);
int32_t hex_storage_event_poll(int32_t token,int32_t *volume,int32_t *kind);
int32_t hex_storage_event_post(int32_t volume,int32_t kind,int32_t isr);
int32_t hex_storage_event_dropped(void);
#ifdef __cplusplus
}
#endif
#endif
