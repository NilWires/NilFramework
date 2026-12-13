#include "runtime_internal.h"
#include "nilframework_callbacks.h"
#include <stddef.h>
/* Immutable invocation lists. The list itself roots every target across GC.
   Capacity is deliberately bounded; no native allocations or recursion. */
typedef struct HaDelegate {
  HaObject header;
  HaObject *target;
  struct HaDelegate *previous;
  void *method;
  int32_t arity, is_static;
} HaDelegate;
enum { CALLBACK_LIMIT = 32 };
static const uint32_t delegate_refs[] = {offsetof(HaDelegate, target),
                                         offsetof(HaDelegate, previous)};
const HaType ha_action_type = {HA_RUNTIME_ABI,        sizeof(HaDelegate), 2,
                               delegate_refs,         HA_TYPE_FIXED,      0,
                               &ha_delegate_base_type};
const HaType ha_pin_callback_type = {
    HA_RUNTIME_ABI,        sizeof(HaDelegate), 2,
    delegate_refs,         HA_TYPE_FIXED,      0,
    &ha_delegate_base_type};
static int valid(HaContext *c, HaObject *v) {
  return v && ha_object_owned_internal(c, v) &&
         v->type->base_type == &ha_delegate_base_type &&
         v->type->object_bytes == sizeof(HaDelegate) &&
         v->type->reference_count == 2 && v->type->reference_offsets &&
         v->type->reference_offsets[0] == offsetof(HaDelegate, target) &&
         v->type->reference_offsets[1] == offsetof(HaDelegate, previous);
}
static int flatten(HaContext *c, HaObject *v, HaDelegate **out) {
  int n = 0;
  HaDelegate *p = (HaDelegate *)v;
  while (p) {
    if (n == CALLBACK_LIMIT || !valid(c, (HaObject *)p)) {
      ha_exception_raise(c, HA_EX_INVALID_OPERATION);
      return -1;
    }
    out[n++] = p;
    p = p->previous;
  }
  for (int i = 0; i < n / 2; i++) {
    HaDelegate *t = out[i];
    out[i] = out[n - 1 - i];
    out[n - 1 - i] = t;
  }
  return n;
}
HaObject *ha_delegate_new(HaContext *c, const HaType *type, HaObject *target,
                          void *method, int32_t arity, int32_t is_static) {
  if (!type || type->base_type != &ha_delegate_base_type ||
      type->object_bytes != sizeof(HaDelegate) || !method || arity < 0 ||
      arity > HA_CALLBACK_ARGUMENTS || (is_static != 0 && is_static != 1)) {
    ha_exception_raise(c, HA_EX_NOT_SUPPORTED);
    return NULL;
  }
  if (!is_static && !target) {
    ha_exception_raise(c, HA_EX_NULL_REFERENCE);
    return NULL;
  }
  HaRootFrame frame = {0};
  if (ha_roots_push(c, &frame, &target, 1) != HA_OK) {
    ha_exception_raise(c, HA_EX_INVALID_OPERATION);
    return NULL;
  }
  HaDelegate *d = (HaDelegate *)ha_alloc(c, type);
  if (d) {
    d->target = target;
    d->previous = NULL;
    d->method = method;
    d->arity = arity;
    d->is_static = is_static;
  }
  ha_roots_pop(c, &frame);
  if (!d)
    ha_exception_raise(c, HA_EX_OOM);
  return (HaObject *)d;
}
static int same(HaDelegate *a, HaDelegate *b) {
  return a->header.type == b->header.type && a->target == b->target &&
         a->method == b->method && a->is_static == b->is_static &&
         a->arity == b->arity;
}
int32_t ha_delegate_equal(HaContext *c, HaObject *a, HaObject *b) {
  if (a == b)
    return 1;
  if (!a || !b)
    return 0;
  HaDelegate *x[CALLBACK_LIMIT], *y[CALLBACK_LIMIT];
  int n = flatten(c, a, x), m = flatten(c, b, y);
  if (n < 0 || m < 0 || n != m)
    return 0;
  for (int i = 0; i < n; i++)
    if (!same(x[i], y[i]))
      return 0;
  return 1;
}
static HaObject *build(HaContext *c, HaObject *a, HaObject *b, int remove) {
  HaDelegate *x[CALLBACK_LIMIT * 2], *y[CALLBACK_LIMIT];
  int n = flatten(c, a, x), m = flatten(c, b, y);
  if (n < 0 || m < 0)
    return NULL;
  if (a && b && a->type != b->type) {
    ha_exception_raise(c, HA_EX_ARGUMENT);
    return NULL;
  }
  if (remove) {
    int found = -1;
    for (int i = n - m; m > 0 && i >= 0; i--) {
      int j = 0;
      while (j < m && same(x[i + j], y[j]))
        j++;
      if (j == m) {
        found = i;
        break;
      }
    }
    if (found < 0)
      return a;
    for (int i = found; i < n - m; i++)
      x[i] = x[i + m];
    n -= m;
  } else {
    if (n + m > CALLBACK_LIMIT) {
      ha_exception_raise(c, HA_EX_INVALID_OPERATION);
      return NULL;
    }
    for (int i = 0; i < m; i++)
      x[n++] = y[i];
  }
  HaObject *roots[] = {a, b, NULL};
  HaRootFrame frame = {0};
  if (ha_roots_push(c, &frame, roots, 3) != HA_OK) {
    ha_exception_raise(c, HA_EX_INVALID_OPERATION);
    return NULL;
  }
  for (int i = 0; i < n; i++) {
    HaDelegate *d = (HaDelegate *)ha_alloc(c, x[i]->header.type);
    if (!d) {
      ha_exception_raise(c, HA_EX_OOM);
      roots[2] = NULL;
      break;
    }
    d->target = x[i]->target;
    d->method = x[i]->method;
    d->arity = x[i]->arity;
    d->is_static = x[i]->is_static;
    d->previous = (HaDelegate *)roots[2];
    roots[2] = (HaObject *)d;
  }
  HaObject *result = roots[2];
  HaStatus status = c->status;
  ha_roots_pop(c, &frame);
  c->status = status;
  return result;
}
HaObject *ha_delegate_combine(HaContext *c, HaObject *a, HaObject *b) {
  if (!a)
    return b;
  if (!b)
    return a;
  return build(c, a, b, 0);
}
HaObject *ha_delegate_remove(HaContext *c, HaObject *a, HaObject *b) {
  if (!a || !b)
    return a;
  return build(c, a, b, 1);
}
static void invoke(HaContext *c, HaObject *v, HaObject *a, HaObject *b,
                   int arity) {
  if (!v) {
    ha_exception_raise(c, HA_EX_NULL_REFERENCE);
    return;
  }
  HaDelegate *list[CALLBACK_LIMIT];
  int n = flatten(c, v, list);
  if (n < 0)
    return;
  HaObject *roots[] = {v, a, b};
  HaRootFrame frame = {0};
  if (ha_roots_push(c, &frame, roots, 3) != HA_OK) {
    ha_exception_raise(c, HA_EX_INVALID_OPERATION);
    return;
  }
  for (int i = 0; i < n; i++) {
    HaDelegate *d = list[i];
    if (d->arity != arity || !d->method) {
      ha_exception_raise(c, HA_EX_NOT_SUPPORTED);
      break;
    }
    if (arity == 0) {
      if (d->is_static)
        ((void (*)(HaContext *))d->method)(c);
      else
        ((void (*)(HaContext *, HaObject *))d->method)(c, d->target);
    } else if (arity == 1) {
      if (d->is_static)
        ((void (*)(HaContext *, HaObject *))d->method)(c, a);
      else
        ((void (*)(HaContext *, HaObject *, HaObject *))d->method)(c, d->target,
                                                                   a);
    } else {
      if (d->is_static)
        ((void (*)(HaContext *, HaObject *, HaObject *))d->method)(c, a, b);
      else
        ((void (*)(HaContext *, HaObject *, HaObject *, HaObject *))d->method)(
            c, d->target, a, b);
    }
    if (ha_exception_pending(c))
      break;
  }
  HaStatus status = c->status;
  ha_roots_pop(c, &frame);
  c->status = status;
}
void ha_delegate_invoke0(HaContext *c, HaObject *v) {
  invoke(c, v, NULL, NULL, 0);
}
void ha_delegate_invoke1(HaContext *c, HaObject *v, HaObject *a) {
  invoke(c, v, a, NULL, 1);
}
void ha_delegate_invoke2(HaContext *c, HaObject *v, HaObject *a, HaObject *b) {
  invoke(c, v, a, b, 2);
}
int32_t ha_delegate_validate(HaContext *c,HaObject *v,const HaType *type,int32_t arity) {
  if(!v || !valid(c,v) || v->type!=type) {
    ha_exception_raise(c,v ? HA_EX_ARGUMENT : HA_EX_ARGUMENT_NULL);return 0;
  }
  HaDelegate *list[CALLBACK_LIMIT];int n=flatten(c,v,list);
  if(n<0)return 0;
  for(int i=0;i<n;i++)if(list[i]->arity!=arity || !list[i]->method) {
    ha_exception_raise(c,HA_EX_ARGUMENT);return 0;
  }
  return 1;
}
void ha_delegate_visit(HaContext *c,HaObject *v,const HaType *type,HaCallbackVisitor visitor,
                       const HaCallbackValue *args,HaCallbackValue *result) {
  if(!visitor || !v || !valid(c,v) || v->type!=type) {
    ha_exception_raise(c,HA_EX_ARGUMENT);return;
  }
  HaDelegate *list[CALLBACK_LIMIT];int n=flatten(c,v,list);
  if(n<0)return;
  HaRootFrame frame={0};
  if(ha_roots_push(c,&frame,&v,1)!=HA_OK){ha_exception_raise(c,HA_EX_INVALID_OPERATION);return;}
  for(int i=0;i<n;i++) {
    HaDelegate *d=list[i];
    visitor(c,d->method,d->target,d->is_static,args,result);
    if(c->pending_exception)break;
  }
  HaStatus status=c->status;ha_roots_pop(c,&frame);c->status=status;
}
