#include "runtime_internal.h"
#include <stdatomic.h>

static const uint32_t refs[] = { offsetof(HaException, message), offsetof(HaException, inner), offsetof(HaException, param_name) };
#define TYPE(parent) { HA_RUNTIME_ABI, sizeof(HaException), 3, refs, HA_TYPE_FIXED, 0, parent }
const HaType ha_exception_types[] = {
    TYPE(NULL), TYPE(&ha_exception_types[0]), TYPE(&ha_exception_types[1]), TYPE(&ha_exception_types[1]), TYPE(&ha_exception_types[1]),
    TYPE(&ha_exception_types[1]), TYPE(&ha_exception_types[5]), TYPE(&ha_exception_types[5]), TYPE(&ha_exception_types[9]), TYPE(&ha_exception_types[1]),
    TYPE(&ha_exception_types[9]), TYPE(&ha_exception_types[1]), TYPE(&ha_exception_types[1]), TYPE(&ha_exception_types[0]), TYPE(&ha_exception_types[1]), TYPE(&ha_exception_types[1]), TYPE(&ha_exception_types[1]), TYPE(&ha_exception_types[1]), TYPE(&ha_exception_types[1])
};
#undef TYPE
static const char *const messages[] = {
    "Exception of type 'System.Exception' was thrown.", "System error.",
    "Object reference not set to an instance of an object.", "Index was outside the bounds of the array.",
    "Insufficient memory to continue the execution of the program.", "Value does not fall within the expected range.",
    "Value cannot be null.", "Specified argument was out of the range of valid values.",
    "Arithmetic operation resulted in an overflow.", "Overflow or underflow in the arithmetic operation.",
    "Attempted to divide by zero.", "Operation is not valid due to the current state of the object.",
    "Specified method is not supported.", "Error in the application.", "One of the identified items was in an invalid format.", "The type initializer threw an exception.", "Specified cast is not valid.", "The method or operation is not implemented.", "The operation has timed out."
};

static int type_is(const HaType *actual, const HaType *expected)
{
    for (int depth = 0; actual && depth < 64; ++depth, actual = actual->base_type)
        if (actual == expected) return 1;
    return 0;
}
static int valid_exception(HaContext *c, HaObject *object)
{
    return ha_object_owned_internal(c, object) && type_is(object->type, &ha_exception_types[0]);
}

void ha_exception_context_init(HaContext *c)
{
    c->pending_exception = NULL;
    c->emergency_oom.header.type = &ha_exception_types[HA_EX_OOM - 1];
    c->emergency_oom.message = &c->oom_message.sequence.header;
    c->emergency_oom.inner = NULL;
    c->emergency_oom.param_name = NULL;
    c->emergency_oom.default_message = (HA_EX_OOM << 1) | 1u;
    c->emergency_oom.type_message = NULL; c->emergency_oom.type_message_length = 0;
    c->oom_message.sequence.header.type = &ha_string_type;
    c->oom_message.sequence.flags = 1u;
    int32_t length = 0;
    const char *text = messages[HA_EX_OOM - 1];
    while (text[length] && length < 79) { c->oom_message.chars[length] = (uint16_t)(unsigned char)text[length]; ++length; }
    c->oom_message.chars[length] = 0;
    c->oom_message.sequence.length = length;
}

HaObject *ha_exception_pending(HaContext *c) { return c && c->first ? c->pending_exception : NULL; }
void ha_exception_clear(HaContext *c) { if (c) { c->pending_exception=NULL; c->eh_target=NULL; c->eh_handler=0; c->eh_searched=0; } }
void ha_exception_restore(HaContext *c, HaObject *exception) { if (c) { ha_exception_clear(c); c->pending_exception=exception; } }
HaObject *ha_exception_take(HaContext *c) { HaObject *value = ha_exception_pending(c); ha_exception_clear(c); return value; }
int32_t ha_exception_matches(HaContext *c, int32_t kind)
{
    HaObject *value = ha_exception_pending(c);
    return value && kind >= 1 && kind <= 19 && type_is(value->type, &ha_exception_types[kind - 1]);
}
int32_t ha_exception_kind(HaContext *c)
{
    HaObject *value = ha_exception_pending(c);
    if (!value) return 0;
    for (int32_t i = 0; i < 19; ++i) if (value->type == &ha_exception_types[i]) return i + 1;
    return HA_EX_EXCEPTION;
}

HaObject *ha_exception_create(HaContext *c, int32_t kind, HaObject *message, HaObject *inner, HaObject *param_name, int32_t use_default_message)
{
    if (!c || !c->first || kind < 1 || kind > 19) return NULL;
    HaObject *roots[3] = {message,inner,param_name};
    HaRootFrame frame = {0};
    if (ha_roots_push(c, &frame, roots, 3) != HA_OK) { ha_exception_restore(c,&c->emergency_oom.header); return NULL; }
    HaException *exception = (HaException *)ha_alloc(c, &ha_exception_types[kind - 1]);
    if (exception) { exception->message = message; exception->inner = inner; exception->param_name = param_name; exception->default_message = ((uint32_t)kind << 1) | (use_default_message != 0); }
    HaStatus status = c->status;
    ha_roots_pop(c, &frame); c->status = status;
    if (!exception) ha_exception_restore(c,&c->emergency_oom.header);
    return (HaObject *)exception;
}
HaObject *ha_exception_new(HaContext *c, int32_t kind, HaObject *message, HaObject *inner)
{
    return ha_exception_create(c, kind, message, inner, NULL, 1);
}
/* Stable debugger rendezvous: never allocates, calls managed code or mutates context.
 * The volatile marker plus noinline preserve a real breakpoint location at O2. */
#if defined(_MSC_VER)
__declspec(noinline)
#elif defined(__clang__)
__attribute__((noinline,optnone))
#else
__attribute__((noinline,noclone,noipa))
#endif
void ha_debug_exception(HaContext *c,HaObject *exception,int32_t phase)
{
    atomic_signal_fence(memory_order_seq_cst);
    HaContext *volatile context_marker=c; HaObject *volatile exception_marker=exception;
    volatile int32_t marker=phase; (void)marker; (void)context_marker; (void)exception_marker;
    atomic_signal_fence(memory_order_seq_cst);
}
void ha_exception_raise(HaContext *c, int32_t kind)
{
    if (!c || !c->first) return;
    if (kind == HA_EX_OOM) { ha_exception_restore(c,&c->emergency_oom.header); ha_debug_exception(c,c->pending_exception,1); return; }
    HaObject *exception = ha_exception_new(c, kind, NULL, NULL);
    if (exception) ha_exception_restore(c,exception);
    if (c->pending_exception) ha_debug_exception(c,c->pending_exception,1);
}
void ha_exception_raise_status(HaContext *c, int32_t operation)
{
    if (!c) return;
    int32_t kind = HA_EX_INVALID_OPERATION;
    switch (c->status) {
        case HA_OUT_OF_MEMORY: kind = HA_EX_OOM; break;
        case HA_BAD_ARGUMENT: kind = operation == 1 ? HA_EX_OVERFLOW : HA_EX_ARGUMENT_RANGE; break;
        case HA_INDEX_OUT_OF_RANGE: kind = operation == 1 ? HA_EX_INDEX : HA_EX_ARGUMENT_RANGE; break;
        case HA_OK: kind = HA_EX_OOM; break;
        default: break;
    }
    ha_exception_raise(c, kind);
}
void ha_exception_throw(HaContext *c, HaObject *exception)
{
    if (!c || !c->first) return;
    if (!exception) { ha_exception_raise(c, HA_EX_NULL_REFERENCE); return; }
    if (!valid_exception(c, exception)) { ha_exception_raise(c, HA_EX_INVALID_OPERATION); return; }
    ha_exception_restore(c,exception);
    ha_debug_exception(c,exception,1);
}

HaObject *ha_exception_inner(HaContext *c, HaObject *object)
{
    if (!valid_exception(c, object)) { ha_exception_raise(c, object ? HA_EX_INVALID_OPERATION : HA_EX_NULL_REFERENCE); return NULL; }
    return ((HaException *)object)->inner;
}
HaObject *ha_exception_param(HaContext *c, HaObject *object)
{
    if (!valid_exception(c, object)) { ha_exception_raise(c, object ? HA_EX_INVALID_OPERATION : HA_EX_NULL_REFERENCE); return NULL; }
    return ((HaException *)object)->param_name;
}
static HaSequence *ascii_literal(HaContext *c, const char *text)
{
    uint16_t chars[128]; int32_t length = 0;
    while (text[length] && length < 127) { chars[length] = (uint16_t)(unsigned char)text[length]; ++length; }
    return ha_string_literal(c, chars, length);
}
HaObject *ha_exception_message(HaContext *c, HaObject *object)
{
    if (!valid_exception(c, object)) { ha_exception_raise(c, object ? HA_EX_INVALID_OPERATION : HA_EX_NULL_REFERENCE); return NULL; }
    HaException *exception = (HaException *)object;
    if (exception->message && !exception->param_name) return exception->message;
    int32_t kind = (int32_t)(exception->default_message >> 1);
    if (kind < 1 || kind > 19) kind = 1;
    for (int32_t i = 0; i < 19; ++i) if (object->type == &ha_exception_types[i]) { kind = i + 1; break; }
    HaRootFrame frame = {0};
    if (ha_roots_push(c, &frame, &object, 1) != HA_OK) { ha_exception_raise(c, HA_EX_OOM); return NULL; }
    if (!exception->message) {
        const char *text_value = messages[kind - 1];
        if (!(exception->default_message & 1u) && kind == HA_EX_SYSTEM) text_value = "Exception of type 'System.SystemException' was thrown.";
        if (!(exception->default_message & 1u) && kind == HA_EX_APPLICATION) text_value = "Exception of type 'System.ApplicationException' was thrown.";
        HaSequence *text = exception->type_message && (kind == HA_EX_EXCEPTION || (!(exception->default_message & 1u) && (kind == HA_EX_SYSTEM || kind == HA_EX_APPLICATION))) ? ha_string_literal(c,exception->type_message,exception->type_message_length) : ascii_literal(c, text_value);
        if (text) exception->message = &text->header;
    }
    HaSequence *result = (HaSequence *)exception->message;
    if (result && exception->param_name && ha_sequence_length(c, (HaSequence *)exception->param_name) > 0) {
        HaSequence *prefix = ascii_literal(c, " (Parameter '");
        HaSequence *suffix = prefix ? ascii_literal(c, "')") : NULL;
        result = suffix ? ha_string_concat4(c, result, prefix, (HaSequence *)exception->param_name, suffix) : NULL;
    }
    ha_roots_pop(c, &frame);
    if (!result) { ha_exception_raise(c, HA_EX_OOM); return NULL; }
    return &result->header;
}

int32_t ha_object_type_equals(HaObject *object, const HaType *type) { return object && object->type == type; }
int32_t ha_object_is(HaObject *object, const HaType *type) { return object && type_is(object->type,type); }
int32_t ha_exception_matches_type(HaContext *c, const HaType *type) { return ha_object_is(ha_exception_pending(c), type); }
void ha_exception_init(HaContext *c, HaObject *object, int32_t kind, HaObject *message, HaObject *inner, HaObject *param_name, int32_t use_default_message)
{
    if (!valid_exception(c,object) || kind < 1 || kind > 19) { ha_exception_raise(c, HA_EX_INVALID_OPERATION); return; }
    HaException *e = (HaException *)object;
    e->message = message; e->inner = inner; e->param_name = param_name; e->default_message = ((uint32_t)kind << 1) | (use_default_message != 0);
}

void ha_exception_set_type_message(HaObject *object, const uint16_t *message, int32_t length)
{
    HaException *exception = (HaException *)object; exception->type_message = message; exception->type_message_length = length;
}
