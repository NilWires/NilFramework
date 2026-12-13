#include "crypto_model.c"
#include "nilframework_runtime.h"
#include "nilframework_x509.h"
#include <stdalign.h>
/* A wait of the managed socket or TLS stream runs the scheduler; this model has no GPIO events. */
int32_t hex_gpio_irq_poll_timed(int32_t *pin,int32_t *edge,int32_t *generation,int64_t *time){(void)pin;(void)edge;(void)generation;(void)time;return 0;}
int32_t hex_gpio_irq_dropped(void){return 0;}
int32_t hex_gpio_count(void){return 48;}
int32_t hex_gpio_close(int32_t pin){(void)pin;return -1;}
#ifndef TLS_MODEL_SDK
static HaContext context;alignas(max_align_t)static uint8_t arena[196608];extern int32_t ha_entry(HaContext *);
#endif
int tls_model_reset(int mode){static int decoder;if(initialize())return -1;if(!decoder){if(hex_x509_bearssl_init())return -2;decoder=1;}if(opened || !erased())return -3;peer_variant=mode<4?mode:0;errors=entropy_fail=clock_fail=0;tamper=mode==13;close_notify=1;utc=mode==10?FIXTURE_EXPIRED_TICKS:FIXTURE_UTC_TICKS;monotonic=0;entropy_fail=mode==11;clock_fail=mode==12;return 0;}
int tls_model_status(void){return opened || errors || !erased();}
#ifndef TLS_MODEL_SDK
int run_managed_tls(void){if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1;context.stress_gc=1;size_t baseline=0;for(int i=0;i<3;i++){int result=ha_entry(&context);if(result!=255 || context.pending_exception)return 1000+result;if(tls_model_status() || context.roots || context.value_roots || context.handles || context.eh_frames)return 2;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 3;if(i && baseline!=stats.allocated_payload_bytes)return 4;baseline=stats.allocated_payload_bytes;}context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 5;return 0;}
#endif
