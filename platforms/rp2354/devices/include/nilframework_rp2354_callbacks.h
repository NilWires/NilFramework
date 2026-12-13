#ifndef NILFRAMEWORK_RP2354_CALLBACKS_H
#define NILFRAMEWORK_RP2354_CALLBACKS_H
#include "nilframework_callbacks.h"
/* Bind once after ha_context_init. Main core/thread mode with IRQs enabled.
 * Dispose all registrations, then ha_callbacks_unbind before context teardown. */
HaCallbackStatus hex_rp2354_callbacks_bind(HaContext *,HaCallbackRegistry *);
#endif
