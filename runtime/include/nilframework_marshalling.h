#ifndef NILFRAMEWORK_MARSHALLING_H
#define NILFRAMEWORK_MARSHALLING_H
#include "nilframework_callbacks.h"
#define HA_MARSHAL_ABI 1u
#define HA_MARSHAL_SCRATCH_BYTES 2048u
#ifdef __cplusplus
extern "C" {
#endif
enum { HA_MARSHAL_STRING=7, HA_MARSHAL_STRUCT=8, HA_MARSHAL_U8=9,
       HA_MARSHAL_I8=10, HA_MARSHAL_I16=11, HA_MARSHAL_U16=12,
       HA_MARSHAL_CHAR=13, HA_MARSHAL_BOOL=14 };
typedef enum { HA_MARSHAL_OK=0, HA_MARSHAL_ARGUMENT=1, HA_MARSHAL_CAPACITY=2,
               HA_MARSHAL_ENCODING=3, HA_MARSHAL_NATIVE=4, HA_MARSHAL_BUSY=5 } HaMarshalStatus;
/* Null is {NULL,-1}; empty is {NULL,0}. Embedded NUL is ordinary UTF-8 data. */
typedef struct HaUtf8View { const uint8_t *data; int32_t length; } HaUtf8View;
typedef struct HaMarshalType HaMarshalType;
typedef struct HaMarshalField { uint32_t managed_offset,native_offset; const HaMarshalType *type; } HaMarshalField;
struct HaMarshalType {
    uint32_t kind,managed_bytes,native_bytes,native_alignment,field_count;
    const HaMarshalField *fields;
    const HaType *managed_type;
};
typedef struct HaMarshalSignature { const HaMarshalType *result; uint32_t count; const HaMarshalType *arguments[4]; } HaMarshalSignature;
typedef struct HaMarshalFrame { HaContext *context; uint8_t *data; uint32_t capacity,used,active; } HaMarshalFrame;
typedef struct HaMarshalScope { HaRootFrame roots; HaValueRoot values; } HaMarshalScope;
extern const HaMarshalType ha_mt_void,ha_mt_i32,ha_mt_u32,ha_mt_i64,ha_mt_u64,ha_mt_f32,ha_mt_f64,
    ha_mt_string,ha_mt_u8,ha_mt_i8,ha_mt_i16,ha_mt_u16,ha_mt_char,ha_mt_bool;
int32_t ha_marshal_frame_init(HaMarshalFrame *,HaContext *,void *,uint32_t);
int32_t ha_marshal_frame_reset(HaMarshalFrame *);
void *ha_marshal_alloc(HaMarshalFrame *,uint32_t,uint32_t);
int32_t ha_marshal_contains(const HaMarshalFrame *,const void *,uint32_t);
int32_t ha_marshal_utf8(HaMarshalFrame *,HaUtf8View *,const uint8_t *,int32_t);
/* Compiler-facing conversions. Managed storage must be rooted using scope. */
int32_t ha_marshal_scope_enter(HaContext *,HaMarshalScope *,void *,const HaType *);
void ha_marshal_scope_leave(HaContext *,HaMarshalScope *);
int32_t ha_marshal_pack(HaContext *,HaMarshalFrame *,const HaMarshalType *,const void *,void *);
int32_t ha_marshal_unpack(HaContext *,HaMarshalFrame *,const HaMarshalType *,const void *,void *);
void ha_marshal_raise(HaContext *,int32_t);
int32_t ha_marshal_ref_disjoint(const HaMarshalType *,const void *,const HaMarshalType *,const void *);
/* Exports share the bound owner-context guard with callbacks. No allocation. */
int32_t ha_marshal_export_allowed(HaMarshalFrame *);
int32_t ha_marshal_export_storage(const HaMarshalFrame *,const HaMarshalType *,const void *);
/* Pure native deep copy for an IRQ producer. No GC, allocation or context read.
 * Borrowed source pointers must be valid until this bounded copy returns. */
int32_t ha_marshal_clone(HaMarshalFrame *,const HaMarshalType *,const void *,void *);
void ha_marshal_export_end(HaMarshalFrame *,uint32_t,int32_t);
/* Validate frame-owned native input, including nested UTF-8 views. */
int32_t ha_marshal_validate(const HaMarshalFrame *,const HaMarshalType *,const void *,const void *,uint32_t);
int32_t ha_callback_register_marshaled(HaContext *,HaObject *,const HaType *,const HaMarshalSignature *,HaCallbackVisitor);
HaCallbackStatus ha_callback_invoke_marshaled(HaCallbackRegistry *,int32_t,HaMarshalFrame *,
    const HaMarshalSignature *,const HaCallbackValue *,HaCallbackValue *);
#ifdef __cplusplus
}
#endif
#endif
