#include "nilframework_stacktrace.h"
#include <limits.h>
typedef struct {
  HaObject header;
  HaHandle handle;
  HaObject *exception; /* Weak: intentionally absent from the reference map. */
  int32_t count, truncated;
  HexTraceFrame frames[HEX_TRACE_MAX_FRAMES];
} Trace;
const HaType hex_trace_frame_type = {
    HA_RUNTIME_ABI, sizeof(HexTraceFrame), 0, NULL, HA_TYPE_VALUE, 0, NULL};
static const HaType record_type = {
    HA_RUNTIME_ABI, sizeof(Trace), 0, NULL, HA_TYPE_FIXED, 0, NULL};
static const HaType characters = {
    HA_RUNTIME_ABI, sizeof(HaSequence), 0, NULL, HA_TYPE_VALUE_ARRAY, 2, NULL};
typedef struct {
  HaObject header;
  HaHandle handle;
  HaObject *owner, *target;
} Weak;
static const HaType weak_type = {
    HA_RUNTIME_ABI, sizeof(Weak), 0, NULL, HA_TYPE_FIXED, 0, NULL};
static int weak_handle(const HaHandle *h) {
  return h && h->object && h->object->type == &weak_type &&
         h == &((Weak *)h->object)->handle;
}
int hex_trace_handle(const HaHandle *handle) {
  return weak_handle(handle) ||
         (handle && handle->object && handle->object->type == &record_type &&
          handle == &((const Trace *)handle->object)->handle);
}
static Trace *find(HaContext *c, HaObject *exception) {
  for (HaHandle *h = c->handles; h; h = h->next)
    if (hex_trace_handle(h) && h->object->type == &record_type &&
        ((Trace *)h->object)->exception == exception)
      return (Trace *)h->object;
  return NULL;
}
void hex_trace_collect(HaContext *c, int (*live)(HaContext *, HaObject *),
                       void (*keep)(HaContext *, HaObject *)) {
  for (HaHandle *h = c->handles, *next; h; h = next) {
    next = h->next;
    if (!hex_trace_handle(h))
      continue;
    if (weak_handle(h)) {
      Weak *weak = (Weak *)h->object;
      if (live(c, weak->owner)) {
        if (weak->target && !live(c, weak->target))
          weak->target = NULL;
        keep(c, &weak->header);
      } else {
        weak->owner = NULL;
        weak->target = NULL;
        (void)ha_handle_release(c, h);
      }
      continue;
    }
    Trace *trace = (Trace *)h->object;
    if (live(c, trace->exception))
      keep(c, &trace->header);
    else {
      trace->exception = NULL;
      (void)ha_handle_release(c, h);
    }
  }
}
void hex_trace_thrown(HaContext *c, HaObject *exception, int32_t phase) {
  if (!c || !exception || phase != 1 || c->collecting ||
      exception == &c->emergency_oom.header)
    return;
  int enabled = 0;
  for (HaValueRoot *root = c->value_roots; root; root = root->next)
    if (root->type == &hex_trace_frame_type) {
      enabled = 1;
      break;
    }
  if (!enabled)
    return;
  /* Allocation/GC failure in diagnostics must never replace the exception. */
  HaStatus saved = c->status;
  Trace *trace = find(c, exception);
  if (!trace) {
    trace = (Trace *)ha_alloc(c, &record_type);
    if (!trace) {
      c->status = saved;
      return;
    }
    trace->exception = exception;
    if (ha_handle_acquire(c, &trace->handle, &trace->header) != HA_OK) {
      c->status = saved;
      return;
    }
  }
  trace->count = 0;
  trace->truncated = 0;
  for (HaValueRoot *root = c->value_roots; root; root = root->next) {
    if (root->type != &hex_trace_frame_type)
      continue;
    if (trace->count == HEX_TRACE_MAX_FRAMES) {
      trace->truncated = 1;
      break;
    }
    trace->frames[trace->count++] = *(const HexTraceFrame *)root->data;
  }
  c->status = saved;
}
static int digits(uint32_t n) {
  int count = 1;
  while (n >= 10) {
    n /= 10;
    count++;
  }
  return count;
}
static void ascii(uint16_t *text, int *at, const char *value) {
  while (*value)
    text[(*at)++] = (uint8_t)*value++;
}
static void decimal(uint16_t *text, int *at, uint32_t n) {
  int count = digits(n);
  for (int i = count - 1; i >= 0; i--) {
    text[*at + i] = (uint16_t)('0' + n % 10);
    n /= 10;
  }
  *at += count;
}
HaObject *hex_stack_trace(HaContext *c, HaObject *exception) {
  if (!c || hex_trace_profile_abi5 != HA_RUNTIME_ABI)
    return NULL;
  if (!exception) {
    ha_exception_raise(c, HA_EX_NULL_REFERENCE);
    return NULL;
  }
  Trace *trace = find(c, exception);
  if (!trace || !trace->count)
    return NULL;
  int64_t length = 0;
  for (int i = 0; i < trace->count; i++) {
    const HexTraceFrame *f = &trace->frames[i];
    if (f->name_length < 0 || f->file_length < 0) {
      ha_exception_raise(c, HA_EX_INVALID_OPERATION);
      return NULL;
    }
    length += f->name_length + (sizeof("   at ") - 1) +
              (sizeof("() [IL_") - 1) + 8 + (sizeof("]\n") - 1);
    if (f->file_length && f->line > 0)
      length += f->file_length + 10 + digits((uint32_t)f->line);
  }
  if (trace->truncated)
    length += sizeof("   ... additional frames omitted\n") - 1;
  if (length > INT_MAX) {
    ha_exception_raise(c, HA_EX_OOM);
    return NULL;
  }
  HaObject *roots[2] = {exception, NULL};
  HaRootFrame frame = {0};
  if (ha_roots_push(c, &frame, roots, 2) != HA_OK)
    return NULL;
  HaSequence *buffer = ha_array_new(c, &characters, (int32_t)length);
  roots[1] = (HaObject *)buffer;
  if (!buffer) {
    ha_roots_pop(c, &frame);
    ha_exception_raise(c, HA_EX_OOM);
    return NULL;
  }
  uint16_t *text = (uint16_t *)ha_array_at(c, buffer, 0, 2, 0);
  int at = 0;
  for (int i = 0; i < trace->count; i++) {
    const HexTraceFrame *f = &trace->frames[i];
    ascii(text, &at, "   at ");
    for (int j = 0; j < f->name_length; j++)
      text[at++] = f->name[j];
    ascii(text, &at, "() [IL_");
    uint32_t offset = (uint32_t)f->il;
    for (int digit = 7; digit >= 0; digit--)
      text[at++] = (uint16_t)"0123456789abcdef"[(offset >> (digit * 4)) & 15];
    ascii(text, &at, "]");
    if (f->file_length && f->line > 0) {
      ascii(text, &at, " in ");
      for (int j = 0; j < f->file_length; j++)
        text[at++] = f->file[j];
      ascii(text, &at, ":line ");
      decimal(text, &at, (uint32_t)f->line);
    }
    text[at++] = '\n';
  }
  if (trace->truncated)
    ascii(text, &at, "   ... additional frames omitted\n");
  HaObject *result = (HaObject *)ha_string_from_chars(c, buffer, 0, at);
  ha_roots_pop(c, &frame);
  return result;
}
int32_t hex_trace_records(HaContext *c) {
  int32_t count = 0;
  for (HaHandle *h = c->handles; h; h = h->next)
    if (hex_trace_handle(h) && h->object->type == &record_type)
      count++;
  return count;
}

static Weak *weak_find(HaContext *c, HaObject *owner) {
  for (HaHandle *h = c->handles; h; h = h->next)
    if (weak_handle(h) && ((Weak *)h->object)->owner == owner)
      return (Weak *)h->object;
  return NULL;
}
void hex_weak_bind(HaContext *c, HaObject *owner, HaObject *target) {
  if (!c || hex_trace_profile_abi5 != HA_RUNTIME_ABI)
    return;
  if (!owner) {
    ha_exception_raise(c, HA_EX_NULL_REFERENCE);
    return;
  }
  Weak *weak = weak_find(c, owner);
  if (!weak) {
    HaObject *roots[2] = {owner, target};
    HaRootFrame frame = {0};
    if (ha_roots_push(c, &frame, roots, 2) != HA_OK)
      return;
    weak = (Weak *)ha_alloc(c, &weak_type);
    if (weak) {
      weak->owner = owner;
      weak->target = target;
      if (ha_handle_acquire(c, &weak->handle, &weak->header) != HA_OK)
        weak = NULL;
    }
    ha_roots_pop(c, &frame);
    if (!weak) {
      ha_exception_raise(c, HA_EX_OOM);
      return;
    }
  }
  weak->target = target;
}
HaObject *hex_weak_read(HaContext *c, HaObject *owner) {
  if (!c)
    return NULL;
  if (!owner) {
    ha_exception_raise(c, HA_EX_NULL_REFERENCE);
    return NULL;
  }
  Weak *weak = weak_find(c, owner);
  return weak ? weak->target : NULL;
}
