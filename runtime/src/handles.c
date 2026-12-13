#include "runtime_internal.h"

HaStatus ha_handle_acquire(HaContext *c, HaHandle *h, HaObject *object)
{
    if (!c || !c->first || !h || h->owner) return HA_BAD_ARGUMENT;
    if (object && !ha_object_owned_internal(c,object)) return HA_INVALID_REFERENCE;
    h->object = object; h->owner = c; h->next = c->handles; c->handles = h;
    return HA_OK;
}
HaStatus ha_handle_set(HaContext *c, HaHandle *h, HaObject *object)
{
    if (!c || !h || h->owner != c) return HA_BAD_ARGUMENT;
    if (object && !ha_object_owned_internal(c,object)) return HA_INVALID_REFERENCE;
    h->object = object; return HA_OK;
}
HaObject *ha_handle_get(const HaHandle *h) { return h && h->owner ? h->object : NULL; }
HaStatus ha_handle_release(HaContext *c, HaHandle *h)
{
    if (!c || !h || h->owner != c) return HA_BAD_ARGUMENT;
    HaHandle **link = &c->handles;
    while (*link && *link != h) link = &(*link)->next;
    if (!*link) return HA_BAD_ARGUMENT;
    *link = h->next; h->owner = NULL; h->object = NULL; h->next = NULL;
    return HA_OK;
}
HaStatus ha_buffer_acquire(HaContext *c, HaBuffer *b, HaSequence *array, int32_t start, int32_t count, uint32_t element_bytes)
{
    if (!c || !b || b->handle.owner || !array || start < 0 || count < 0) return HA_BAD_ARGUMENT;
    int32_t length = ha_sequence_length(c,array);
    if (length < 0) return c->status;
    if (array->header.type->kind != HA_TYPE_VALUE_ARRAY || array->header.type->element_bytes != element_bytes) return HA_BAD_ARGUMENT;
    if (start > length || count > length-start) return HA_INDEX_OUT_OF_RANGE;
    HaStatus status = ha_handle_acquire(c,&b->handle,&array->header);
    if (status != HA_OK) return status;
    b->data = (unsigned char *)ha_sequence_data_internal(array) + (size_t)start*element_bytes;
    b->bytes = (size_t)count*element_bytes;
    return HA_OK;
}
HaStatus ha_buffer_release(HaContext *c, HaBuffer *b)
{
    if (!b) return HA_BAD_ARGUMENT;
    HaStatus status = ha_handle_release(c,&b->handle);
    if (status == HA_OK) { b->data = NULL; b->bytes = 0; }
    return status;
}
