#ifndef NILFRAMEWORK_SMOKE_PROBE_H
#define NILFRAMEWORK_SMOKE_PROBE_H
#include <stdint.h>
typedef struct HexSmokeReport {
    uint32_t iteration, stress, allocations, collections, reclaimed, live_objects;
    int32_t checks, exception, gc_ok;
} HexSmokeReport;
extern HexSmokeReport nilframework_smoke_report;
/* Pure runtime probe: no SDK, IO or peripheral dependencies. */
int32_t nilframework_smoke_step(void);
#endif
