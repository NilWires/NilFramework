#ifndef HEX_DEMO_PROFILE_H
#define HEX_DEMO_PROFILE_H
#include "nilframework_runtime.h"
#ifndef HEX_DEMO_HEAP_BYTES
#define HEX_DEMO_HEAP_BYTES 8192
#endif
typedef struct HexDemoProfile
{
    uint32_t samples, phase, max_objects, max_allocated_payload, min_free_payload;
    uint32_t max_unavailable_heap, allocations, collections;
    uint32_t final_objects, final_handles, final_roots, exception_kind;
} HexDemoProfile;
extern HaContext hex_demo_context;
extern volatile HexDemoProfile hex_demo_profile;
int32_t hex_demo_runtime_init(int32_t stress_gc);
void hex_demo_checkpoint(int32_t phase);
int32_t hex_demo_finish(void);
#endif
