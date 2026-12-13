#ifndef NILFRAMEWORK_CALLBACKS_H
#define NILFRAMEWORK_CALLBACKS_H
#include "nilframework_runtime.h"
#define HA_CALLBACK_ABI 2u
#ifdef __cplusplus
extern "C" {
#endif
enum { HA_CALLBACK_CAPACITY=16, HA_CALLBACK_CONTEXTS=4, HA_CALLBACK_ARGUMENTS=4 };
typedef enum {
    HA_CALLBACK_VOID=0, HA_CALLBACK_I32=1, HA_CALLBACK_U32=2,
    HA_CALLBACK_I64=3, HA_CALLBACK_U64=4, HA_CALLBACK_F32=5, HA_CALLBACK_F64=6
} HaCallbackKind;
typedef union HaCallbackValue {
    int32_t i32; uint32_t u32; int64_t i64; uint64_t u64; float f32; double f64;
    void *data; /* Frame-owned native storage for explicit marshalled callbacks. */
} HaCallbackValue;
typedef struct HaCallbackSignature { uint32_t result, count, arguments[HA_CALLBACK_ARGUMENTS]; } HaCallbackSignature;
typedef enum {
    HA_CALLBACK_OK=0, HA_CALLBACK_INVALID_TOKEN=1, HA_CALLBACK_BAD_SIGNATURE=2,
    HA_CALLBACK_BUSY=3, HA_CALLBACK_EXCEPTION=4, HA_CALLBACK_WRONG_CONTEXT=5,
    HA_CALLBACK_BAD_ARGUMENT=6, HA_CALLBACK_NOT_BOUND=7, HA_CALLBACK_LIMIT=8,
    HA_CALLBACK_PENDING_EXCEPTION=9, HA_CALLBACK_CANCELLED=10
} HaCallbackStatus;
/* Typed compiler thunk. Never cast a managed method to an arbitrary C prototype. */
typedef void (*HaCallbackVisitor)(HaContext *,void *method,HaObject *target,int32_t is_static,
                                 const HaCallbackValue *,HaCallbackValue *);
typedef int (*HaCallbackGuard)(HaContext *,void *);
typedef struct HaCallbackSlot {
    HaHandle delegate, error;
    const HaType *type;
    HaCallbackVisitor visitor;
    HaCallbackSignature signature;
    const struct HaMarshalSignature *marshal_signature;
    int32_t token;
    uint32_t active;
} HaCallbackSlot;
/* Caller-owned stable storage. Single owner thread/core, zero-initialize once.
 * Bind after context_init, dispose registrations and unbind before context/arena
 * teardown. Guard must reject IRQs, other threads/cores and forbidden reentry. */
typedef struct HaCallbackRegistry {
    HaContext *owner;
    HaCallbackGuard guard;
    void *guard_state;
    HaCallbackSlot slots[HA_CALLBACK_CAPACITY];
} HaCallbackRegistry;
/* Registry layout changed in ABI 2. Old precompiled storage must fail to link. */
HaCallbackStatus ha_callbacks_bind_v2(HaContext *,HaCallbackRegistry *,HaCallbackGuard,void *);
#define ha_callbacks_bind ha_callbacks_bind_v2
HaCallbackStatus ha_callbacks_unbind(HaContext *,HaCallbackRegistry *);
/* Compiler-facing registration; errors publish a managed exception and return 0. */
int32_t ha_callback_register(HaContext *,HaObject *,const HaType *,const HaCallbackSignature *,HaCallbackVisitor);
int32_t ha_callback_unregister(HaContext *,int32_t);
int32_t ha_callback_is_registered(HaContext *,int32_t);
HaObject *ha_callback_take_exception(HaContext *,int32_t);
/* Native-facing invocation never unwinds across C. Pending callback exceptions
 * become HA_CALLBACK_EXCEPTION, held until take_exception/dispose. C cleanup
 * can run before the managed caller chooses to rethrow. Result is zero on error.
 * Copy argument values; no managed references or native pointers in this ABI. */
HaCallbackStatus ha_callback_invoke(HaCallbackRegistry *,int32_t,const HaCallbackSignature *,
                                   const HaCallbackValue *,HaCallbackValue *);
/* Used by generated thunks, and by ordinary numeric delegate Invoke. */
int32_t ha_delegate_validate(HaContext *,HaObject *,const HaType *,int32_t);
void ha_delegate_visit(HaContext *,HaObject *,const HaType *,HaCallbackVisitor,
                       const HaCallbackValue *,HaCallbackValue *);
#ifdef __cplusplus
}
#endif
#endif
