#ifndef NILFRAMEWORK_STACKTRACE_H
#define NILFRAMEWORK_STACKTRACE_H
#include "nilframework_runtime.h"
#define HEX_TRACE_MAX_FRAMES 16
/* Compiler-private value-root payload. No HaContext/object header extensions. */
typedef struct {
    const uint16_t *name; int32_t name_length, il;
    const uint16_t *file; int32_t file_length, line;
} HexTraceFrame;
extern const HaType hex_trace_frame_type;
extern const uint32_t hex_trace_profile_abi5;
int hex_trace_handle(const HaHandle *);
void hex_trace_collect(HaContext *, int (*live)(HaContext *,HaObject *),void (*keep)(HaContext *,HaObject *));
void hex_trace_thrown(HaContext *,HaObject *,int32_t);
HaObject *hex_stack_trace(HaContext *,HaObject *);
int32_t hex_trace_records(HaContext *);
void hex_weak_bind(HaContext *,HaObject *,HaObject *);
HaObject *hex_weak_read(HaContext *,HaObject *);
#endif
