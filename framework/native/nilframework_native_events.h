#ifndef NILFRAMEWORK_NATIVE_EVENTS_H
#define NILFRAMEWORK_NATIVE_EVENTS_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
/* One serialized managed consumer. BSP locks must protect task/ISR producers
   across all participating cores, and must not spin on an interrupted owner.
   Callbacks are copied and must remain callable for the lifetime of the boot. */
typedef struct {uintptr_t (*lock)(int isr);void (*unlock)(uintptr_t,int isr);} HexNativeEventOps;
/* Initialize/replace only while all native producers are quiescent. */
int hex_native_events_init(uint32_t version,const HexNativeEventOps *);
int32_t hex_custom_event_open(void);
int32_t hex_custom_event_close(int32_t);
int32_t hex_custom_event_poll(int32_t,int32_t *data1,uint32_t *data2);
int32_t hex_custom_event_dropped(void);
int32_t hex_custom_event_post(uint16_t data1,uint32_t data2,int isr);
#ifdef __cplusplus
}
#endif
#endif
