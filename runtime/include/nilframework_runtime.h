#ifndef NILFRAMEWORK_RUNTIME_H
#define NILFRAMEWORK_RUNTIME_H

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#define HA_RUNTIME_ABI 5u

typedef enum {
    HA_OK = 0,
    HA_BAD_ARGUMENT,
    HA_ABI_MISMATCH,
    HA_INVALID_TYPE,
    HA_INVALID_REFERENCE,
    HA_ROOT_ORDER,
    HA_OUT_OF_MEMORY,
    HA_BUSY,
    HA_INDEX_OUT_OF_RANGE
} HaStatus;

typedef struct HaType {
    uint32_t abi_version;
    uint32_t object_bytes; /* Fixed/value size, or sequence header size. */
    uint32_t reference_count;
    const uint32_t *reference_offsets; /* Relative to object/value/struct-array element. */
    uint32_t kind;
    uint32_t element_bytes; /* Array stride; BOX payload offset (zero keeps legacy pointer-size offset). */
    const struct HaType *base_type;
} HaType;

enum { HA_TYPE_FIXED = 0, HA_TYPE_VALUE_ARRAY = 1, HA_TYPE_REFERENCE_ARRAY = 2, HA_TYPE_STRING = 3, HA_TYPE_VALUE = 4, HA_TYPE_STRUCT_ARRAY = 5, HA_TYPE_BOX = 6 };

typedef struct HaObject { const HaType *type; } HaObject;
typedef struct HaByRef { void *address; HaObject *owner; } HaByRef;
typedef struct HaSequence {
    HaObject header;
    int32_t length;
    uint32_t flags;
} HaSequence;
typedef struct HaException {
    HaObject header; HaObject *message; HaObject *inner; HaObject *param_name;
    uint32_t default_message; /* (base constructor kind << 1) | default flag */
    const uint16_t *type_message; int32_t type_message_length; /* Immutable module data. */
} HaException;
typedef struct HaEmergencyString { HaSequence sequence; uint16_t chars[80]; } HaEmergencyString;
enum {
    HA_EX_EXCEPTION = 1, HA_EX_SYSTEM = 2, HA_EX_NULL_REFERENCE = 3,
    HA_EX_INDEX = 4, HA_EX_OOM = 5, HA_EX_ARGUMENT = 6, HA_EX_ARGUMENT_NULL = 7,
    HA_EX_ARGUMENT_RANGE = 8, HA_EX_OVERFLOW = 9, HA_EX_ARITHMETIC = 10,
    HA_EX_DIVIDE_ZERO = 11, HA_EX_INVALID_OPERATION = 12, HA_EX_NOT_SUPPORTED = 13,
    HA_EX_APPLICATION = 14, HA_EX_FORMAT = 15, HA_EX_TYPE_INITIALIZATION = 16, HA_EX_INVALID_CAST = 17, HA_EX_NOT_IMPLEMENTED = 18, HA_EX_TIMEOUT = 19
};

typedef struct HaRootFrame {
    struct HaRootFrame *previous;
    HaObject **slots;
    size_t count;
    struct HaContext *owner;
} HaRootFrame;
typedef int32_t (*HaEhSearch)(struct HaContext *, void *, int32_t);
typedef int32_t (*HaFilter)(struct HaContext *, void *, HaObject *);
typedef struct HaEhFrame {
    struct HaEhFrame *previous;
    HaRootFrame *owner;
    HaEhSearch search;
    void *environment;
    int32_t ip;
} HaEhFrame;
typedef struct HaEhState { HaObject *exception; HaEhFrame *target; int32_t handler, searched; } HaEhState;
typedef struct HaEhBoundary { HaEhFrame *previous; } HaEhBoundary;
HaStatus ha_eh_push(struct HaContext *, HaEhFrame *, HaRootFrame *, HaEhSearch, void *);
void ha_eh_search(struct HaContext *);
int32_t ha_eh_selected(struct HaContext *, HaEhFrame *);
int32_t ha_filter_invoke(struct HaContext *, HaFilter, void *);
HaObject *ha_eh_suspend(struct HaContext *, HaEhState *);
void ha_eh_resume(struct HaContext *, const HaEhState *);
void ha_eh_boundary_enter(struct HaContext *, HaEhBoundary *);
void ha_eh_boundary_leave(struct HaContext *, const HaEhBoundary *);
typedef struct HaValueRoot {
    struct HaValueRoot *next;
    HaRootFrame *owner;
    void *data;
    const HaType *type;
} HaValueRoot;
/* Aggregate storage is scanned in place, including mutations through byref.
 * Registered storage and node must remain stable until owner frame is popped. */
HaStatus ha_value_root_push(struct HaContext *, HaValueRoot *, HaRootFrame *, void *, const HaType *);

/* Caller-owned stable storage, zero-initialize before acquire. Release before
 * storage/context teardown. Strong handles are independent of stack root frames. */
typedef struct HaStatic { HaObject header; struct HaStatic *next; HaObject *error; int32_t state; } HaStatic;
HaStatic *ha_static_get(struct HaContext *, const HaType *);
int32_t ha_static_state(struct HaContext *, HaStatic *);
void ha_static_complete(struct HaContext *, HaStatic *);
typedef struct HaHandle { struct HaHandle *next; struct HaContext *owner; HaObject *object; } HaHandle;
typedef struct HaBuffer { HaHandle handle; void *data; size_t bytes; } HaBuffer;
HaStatus ha_handle_acquire(struct HaContext *, HaHandle *, HaObject *);
HaStatus ha_handle_set(struct HaContext *, HaHandle *, HaObject *);
HaObject *ha_handle_get(const HaHandle *);
HaStatus ha_handle_release(struct HaContext *, HaHandle *);
/* Zero-copy mutable value-array slice; reference arrays/strings are rejected.
 * Buffer holds a strong handle until release, including across asynchronous C IO.
 * Device DMA alignment/cache/coherency requirements remain platform obligations. */
HaStatus ha_buffer_acquire(struct HaContext *, HaBuffer *, HaSequence *, int32_t, int32_t, uint32_t);
HaStatus ha_buffer_release(struct HaContext *, HaBuffer *);
struct HaBlock;
enum { HA_LITERAL_CACHE_SLOTS = 32, HA_FREE_CLASSES = 16 };
typedef struct HaLiteralSlot { const uint16_t *chars; HaSequence *string; } HaLiteralSlot;
typedef struct HaContext {
    struct HaBlock *first;
    HaRootFrame *roots;
    size_t arena_bytes;
    size_t collections;
    size_t allocations;
    HaStatus status;
    uint32_t collecting;
    uint32_t stress_gc;
    HaValueRoot *value_roots;
    HaStatic *statics;
    HaHandle *handles;
    HaObject *pending_exception;
    HaEhFrame *eh_frames, *eh_stop, *eh_target;
    int32_t eh_handler, eh_searched;
    HaException emergency_oom;
    HaEmergencyString oom_message;
    /* Allocator state, not part of the generated-code ABI. free_hint[k]: no free block of the
       size class k or larger lies before this block (NULL: search from the first block); class 0
       is every size. literal_cache remembers where the interned string of a literal is, by the
       address of the literal's characters. */
    struct HaBlock *free_hint[HA_FREE_CLASSES];
    size_t allocated_since_collection; /* Bytes of blocks, headers included. */
    HaLiteralSlot literal_cache[HA_LITERAL_CACHE_SLOTS];
} HaContext;

typedef struct HaHeapStats {
    size_t arena_bytes;
    size_t objects;
    size_t allocated_payload_bytes;
    size_t free_payload_bytes;
    size_t largest_free_payload_bytes;
    size_t block_overhead_bytes;
    size_t collections;
    size_t allocations;
    size_t literal_objects;
} HaHeapStats;

/* No OS, global heap, libc allocation, locks or platform dependencies.
 * All APIs operate on one caller-owned context on one execution context.
 * arena must have max_align_t alignment and remain valid until teardown.
 * Context reinitialization invalidates all objects and registered frames. */
HaStatus ha_context_init(HaContext *context, void *arena, size_t bytes);
/* Initialize frame with {0}; initialize slots to NULL before registration. */
HaStatus ha_roots_push(HaContext *context, HaRootFrame *frame, HaObject **slots, size_t count);
HaStatus ha_roots_pop(HaContext *context, HaRootFrame *frame);
HaStatus ha_collect(HaContext *context);
HaObject *ha_alloc(HaContext *context, const HaType *type);
void *ha_unbox(HaContext *, HaObject *, const HaType *value_type);
HaSequence *ha_array_new(HaContext *context, const HaType *type, int32_t length);
void *ha_array_at(HaContext *context, HaSequence *array, int32_t index, uint32_t element_bytes, uint32_t references);
void ha_array_copy(HaContext *, HaSequence *, int32_t, HaSequence *, int32_t, int32_t);
HaStatus ha_array_initialize(HaContext *, HaSequence *, const unsigned char *, int32_t bytes);
int32_t ha_sequence_length(HaContext *context, HaSequence *sequence);
double ha_math_round(HaContext *, double);
double ha_math_truncate(HaContext *, double);
double ha_math_floor(HaContext *, double);
double ha_math_ceiling(HaContext *, double);
HaSequence *ha_int64_string(HaContext *, int64_t);
HaSequence *ha_uint64_string(HaContext *, uint64_t);
HaSequence *ha_int32_string(HaContext *, int32_t);
HaSequence *ha_string_literal(HaContext *context, const uint16_t *chars, int32_t length);
HaSequence *ha_string_repeat(HaContext *context, int32_t character, int32_t count);
HaSequence *ha_string_from_array(HaContext *context, HaSequence *array);
HaSequence *ha_string_from_chars(HaContext *, HaSequence *, int32_t start, int32_t length);
HaSequence *ha_string_to_array(HaContext *, HaSequence *, int32_t start, int32_t length);
HaSequence *ha_string_concat2(HaContext *, HaSequence *, HaSequence *);
HaSequence *ha_string_concat3(HaContext *, HaSequence *, HaSequence *, HaSequence *);
HaSequence *ha_string_concat4(HaContext *, HaSequence *, HaSequence *, HaSequence *, HaSequence *);
HaSequence *ha_string_substring(HaContext *, HaSequence *, int32_t start, int32_t length);
int32_t ha_string_char(HaContext *, HaSequence *, int32_t index);
int32_t ha_string_equals(HaContext *, HaSequence *, HaSequence *);
int32_t ha_string_is_null_or_empty(HaContext *, HaSequence *);
/* Exception helpers use the same single-threaded context as managed calls.
 * pending is a GC root. take/clear remove it; root a taken reference before GC.
 * new/create may collect; their reference arguments are rooted internally.
 * Allocation failure publishes the context-owned emergency OOM exception.
 * raise/throw publish pending; generated callers check it after native return.
 * restore does not allocate; its argument must be a live exception or NULL. */
extern const HaType ha_action_type, ha_pin_callback_type;
HaObject *ha_delegate_new(HaContext *, const HaType *, HaObject *, void *, int32_t, int32_t);
extern const HaType ha_delegate_base_type;
void ha_delegate_invoke0(HaContext *, HaObject *);
void ha_delegate_invoke1(HaContext *, HaObject *, HaObject *);
void ha_delegate_invoke2(HaContext *, HaObject *, HaObject *, HaObject *);
HaObject *ha_delegate_combine(HaContext *, HaObject *, HaObject *);
HaObject *ha_delegate_remove(HaContext *, HaObject *, HaObject *);
int32_t ha_delegate_equal(HaContext *, HaObject *, HaObject *);
extern const uint32_t ha_numeric_abi_1;
extern const HaType ha_exception_types[19];
int32_t ha_object_type_equals(HaObject *, const HaType *);
int32_t ha_object_is(HaObject *, const HaType *);
int32_t ha_exception_matches_type(HaContext *, const HaType *);
void ha_exception_init(HaContext *, HaObject *, int32_t, HaObject *, HaObject *, HaObject *, int32_t);
void ha_exception_set_type_message(HaObject *, const uint16_t *, int32_t);
HaObject *ha_exception_new(HaContext *, int32_t kind, HaObject *message, HaObject *inner);
HaObject *ha_exception_create(HaContext *, int32_t kind, HaObject *message, HaObject *inner, HaObject *param_name, int32_t use_default_message);
/* phase 1: first chance; phase 2: exception escaping native managed entry. */
void ha_debug_exception(struct HaContext *,HaObject *,int32_t);
void ha_exception_raise(HaContext *, int32_t kind);
void ha_exception_raise_status(HaContext *, int32_t operation);
void ha_exception_throw(HaContext *, HaObject *);
HaObject *ha_exception_pending(HaContext *);
HaObject *ha_exception_take(HaContext *);
void ha_exception_restore(HaContext *, HaObject *);
void ha_exception_clear(HaContext *);
int32_t ha_exception_matches(HaContext *, int32_t kind);
int32_t ha_exception_kind(HaContext *);
HaObject *ha_exception_message(HaContext *, HaObject *);
HaObject *ha_exception_inner(HaContext *, HaObject *);
HaObject *ha_exception_param(HaContext *, HaObject *);
HaStatus ha_heap_stats(HaContext *context, HaHeapStats *stats);
size_t ha_heap_alignment(void);
size_t ha_block_overhead(void);

/* ABI-specific link anchor for generated code. */
extern const uint32_t ha_runtime_abi_5;
#if UINTPTR_MAX == UINT32_MAX
extern const uint32_t ha_runtime_abi_5_ptr32;
#elif UINTPTR_MAX == UINT64_MAX
extern const uint32_t ha_runtime_abi_5_ptr64;
#else
#error Unsupported pointer width
#endif

#ifdef __cplusplus
}
#endif
#endif
