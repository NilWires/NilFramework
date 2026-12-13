#ifdef NILFRAMEWORK_HEAP_DIAGNOSTICS
/* Qualification-only metric: allocator capacities include unsplittable tails.
 * Keep this out of ordinary firmware and leave HaHeapStats/ABI unchanged. */
HaStatus ha_heap_logical_bytes(HaContext *c, size_t *result)
{
    if (!c || !c->first || !result) return HA_BAD_ARGUMENT;
    if (c->collecting) return HA_BUSY;
    size_t total = 0;
    for (HaBlock *b = c->first; b; b = b->next) {
        if (!(b->flags & BLOCK_ALLOCATED)) continue;
        HaObject *object = object_of(b);
        const HaType *type = object->type;
        size_t bytes;
        if (type->kind == HA_TYPE_FIXED || type->kind == HA_TYPE_BOX)
            bytes = type->object_bytes;
        else if (!sequence_bytes(type, ((HaSequence *)object)->length, &bytes))
            return HA_INVALID_TYPE;
        if (bytes > b->capacity || bytes > SIZE_MAX - total) return HA_INVALID_TYPE;
        total += bytes;
    }
    *result = total;
    return HA_OK;
}
#endif
