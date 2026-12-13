#include "runtime_internal.h"
#include <stdalign.h>

enum { BLOCK_ALLOCATED = 1u, BLOCK_MARKED = 2u };

typedef struct HaBlock {
    size_t capacity;
    struct HaBlock *next;
    struct HaBlock *work_next;
    uint32_t flags;
} HaBlock;

const uint32_t ha_numeric_abi_1 = 1;
const HaType ha_delegate_base_type={HA_RUNTIME_ABI,sizeof(HaObject),0,NULL,HA_TYPE_FIXED,0,NULL};
const uint32_t ha_runtime_abi_5 = HA_RUNTIME_ABI;
#if UINTPTR_MAX == UINT32_MAX
const uint32_t ha_runtime_abi_5_ptr32 = HA_RUNTIME_ABI;
#else
const uint32_t ha_runtime_abi_5_ptr64 = HA_RUNTIME_ABI;
#endif

static size_t alignment(void) { return alignof(max_align_t); }
static size_t align_up(size_t n) { return (n + alignment() - 1u) & ~(alignment() - 1u); }
static size_t header_bytes(void) { return align_up(sizeof(HaBlock)); }
static HaObject *object_of(HaBlock *block) { return (HaObject *)((unsigned char *)block + header_bytes()); }
static HaStatus fail(HaContext *c, HaStatus status) { if (c) c->status = status; return status; }

size_t ha_heap_alignment(void) { return alignment(); }
size_t ha_block_overhead(void) { return header_bytes(); }

HaStatus ha_context_init(HaContext *c, void *arena, size_t bytes)
{
    if (!c) return HA_BAD_ARGUMENT;
    c->first = NULL;
    c->roots = NULL;
    c->arena_bytes = 0;
    c->collections = 0;
    c->allocations = 0;
    c->collecting = 0;
    c->stress_gc = 0;
    c->status = HA_OK;
    c->value_roots = NULL;
    c->statics = NULL;
    c->handles = NULL;
    c->pending_exception = NULL;
    c->eh_frames=NULL; c->eh_stop=NULL; c->eh_target=NULL; c->eh_handler=0; c->eh_searched=0;
    for (size_t i = 0; i < HA_FREE_CLASSES; ++i) c->free_hint[i] = NULL;
    c->allocated_since_collection = 0;
    for (size_t i = 0; i < HA_LITERAL_CACHE_SLOTS; ++i) { c->literal_cache[i].chars = NULL; c->literal_cache[i].string = NULL; }
    if (!arena || (uintptr_t)arena % alignment() != 0 ||
        bytes > UINTPTR_MAX - (uintptr_t)arena) return fail(c, HA_BAD_ARGUMENT);
    bytes &= ~(alignment() - 1u);
    if (bytes < header_bytes() + align_up(sizeof(HaObject))) return fail(c, HA_BAD_ARGUMENT);
    HaBlock *first = (HaBlock *)arena;
    first->capacity = bytes - header_bytes();
    first->next = NULL;
    first->work_next = NULL;
    first->flags = 0;
    c->first = first;
    c->arena_bytes = bytes;
    ha_exception_context_init(c);
    return HA_OK;
}

HaStatus ha_roots_push(HaContext *c, HaRootFrame *frame, HaObject **slots, size_t count)
{
    if (!c || !c->first || !frame || (!slots && count)) return fail(c, HA_BAD_ARGUMENT);
    if (c->collecting) return fail(c, HA_BUSY);
    /* A frame that is pushed has its owner set until it is popped, which refuses a second push
       without walking the chain of frames on every managed call. Define HA_ROOTS_EXACT_ORDER to
       walk it as well when diagnosing a frame whose owner field was overwritten. */
    if (frame->owner) return fail(c, HA_ROOT_ORDER);
#ifdef HA_ROOTS_EXACT_ORDER
    for (HaRootFrame *f = c->roots; f; f = f->previous)
        if (f == frame) return fail(c, HA_ROOT_ORDER);
#endif
    frame->slots = slots;
    frame->count = count;
    frame->previous = c->roots;
    frame->owner = c;
    c->roots = frame;
    return fail(c, HA_OK);
}

HaStatus ha_roots_pop(HaContext *c, HaRootFrame *frame)
{
    if (!c || !c->first || !frame) return fail(c, HA_BAD_ARGUMENT);
    if (c->collecting) return fail(c, HA_BUSY);
    if (c->roots != frame || frame->owner != c) return fail(c, HA_ROOT_ORDER);
    while (c->value_roots && c->value_roots->owner == frame) {
        HaValueRoot *root = c->value_roots; c->value_roots = root->next;
        root->owner = NULL; root->next = NULL; root->data = NULL; root->type = NULL;
    }
    while (c->eh_frames && c->eh_frames->owner==frame) {
        HaEhFrame *eh=c->eh_frames; c->eh_frames=eh->previous; eh->owner=NULL; eh->previous=NULL;
    }
    c->roots = frame->previous;
    frame->previous = NULL;
    frame->slots = NULL;
    frame->count = 0;
    frame->owner = NULL;
    return fail(c, HA_OK);
}

/* Blocks are contiguous and address ordered: the first block starts the arena
 * and every block ends where its successor's header begins. An object pointer
 * is therefore proven by its own header in constant time: it must be aligned
 * inside the arena, allocated, carry no unknown flag, and its capacity must
 * lead exactly to its successor (or to the end of the arena). This rejects
 * foreign, misaligned, interior and freed pointers without walking the heap.
 * It is a structural proof, not a defence against a caller that deliberately
 * forges a header inside its own payload; define HA_HEAP_EXACT_LOOKUP to walk
 * the block list instead when diagnosing such corruption. */
static HaBlock *find_object(HaContext *c, HaObject *object)
{
#ifdef HA_HEAP_EXACT_LOOKUP
    for (HaBlock *b = c->first; b; b = b->next)
        if ((b->flags & BLOCK_ALLOCATED) && object_of(b) == object) return b;
    return NULL;
#else
    uintptr_t start = (uintptr_t)c->first, end = start + c->arena_bytes, address = (uintptr_t)object;
    if (address < start + header_bytes() || address >= end || (address - start) % alignment() != 0) return NULL;
    HaBlock *b = (HaBlock *)(address - header_bytes());
    if (!(b->flags & BLOCK_ALLOCATED) || (b->flags & ~(uint32_t)(BLOCK_ALLOCATED | BLOCK_MARKED))) return NULL;
    if (b->capacity > end - address || b->capacity % alignment() != 0) return NULL;
    uintptr_t next = address + b->capacity;
    if (next == end ? b->next != NULL : (uintptr_t)b->next != next) return NULL;
    return b;
#endif
}

static int external_object(HaContext *c, HaObject *object)
{
    return object == &c->emergency_oom.header || object == &c->oom_message.sequence.header;
}
int ha_object_owned_internal(HaContext *c, HaObject *object)
{
    return c && c->first && object && (external_object(c, object) || find_object(c, object) != NULL);
}

static int valid_type(const HaType *type)
{
    if (!type || type->abi_version != HA_RUNTIME_ABI || type->object_bytes < (type->kind == HA_TYPE_VALUE ? 1u : sizeof(HaObject)) ||
        (type->reference_count && (!type->reference_offsets || type->object_bytes < sizeof(HaObject *)))) return 0;
    if (type->kind == HA_TYPE_STRUCT_ARRAY) {
        if ((type->object_bytes!=sizeof(HaSequence) && type->object_bytes!=((sizeof(HaSequence)+7u)&~7u)) || !type->element_bytes) return 0;
        if (type->reference_count && type->element_bytes<sizeof(HaObject *)) return 0;
        for (uint32_t i=0;i<type->reference_count;i++) {
            uint32_t offset=type->reference_offsets[i];
            if (offset%alignof(HaObject *) || offset>type->element_bytes-sizeof(HaObject *)) return 0;
        }
        return 1;
    }
    if (type->kind != HA_TYPE_FIXED && type->kind != HA_TYPE_VALUE && type->kind != HA_TYPE_BOX) {
        if ((type->object_bytes != sizeof(HaSequence) && type->object_bytes!=((sizeof(HaSequence)+7u)&~7u)) || type->reference_count || type->reference_offsets) return 0;
        if (type->kind == HA_TYPE_VALUE_ARRAY) return type->element_bytes == 1 || type->element_bytes == 2 || type->element_bytes == 4 || type->element_bytes == 8;
        if (type->kind == HA_TYPE_REFERENCE_ARRAY) return type->element_bytes == sizeof(HaObject *);
        return type->kind == HA_TYPE_STRING && type->object_bytes==sizeof(HaSequence) && type->element_bytes == 2;
    }
    if (type->element_bytes) {
        if (type->kind!=HA_TYPE_BOX || !type->base_type || type->element_bytes<sizeof(HaObject) ||
            type->element_bytes>type->object_bytes || type->base_type->object_bytes>type->object_bytes-type->element_bytes) return 0;
    }
    /* Field metadata is caller-owned immutable memory. Offset validity is checked
     * before any field traversal; duplicate offsets are harmless but unnecessary. */
    for (uint32_t i = 0; i < type->reference_count; ++i) {
        uint32_t offset = type->reference_offsets[i];
        if (offset < (type->kind == HA_TYPE_VALUE ? 0u : sizeof(HaObject)) || offset % alignof(HaObject *) != 0 ||
            offset > type->object_bytes - sizeof(HaObject *)) return 0;
    }
    return 1;
}

HaStatus ha_value_root_push(HaContext *c, HaValueRoot *root, HaRootFrame *owner, void *data, const HaType *type)
{
    if (!c || !c->first || !root || root->owner || !data || !owner || owner != c->roots || owner->owner != c) return fail(c,HA_BAD_ARGUMENT);
    if (!valid_type(type) || type->kind != HA_TYPE_VALUE) return fail(c,HA_INVALID_TYPE);
    if (c->collecting) return fail(c,HA_BUSY);
    root->owner = owner; root->data = data; root->type = type; root->next = c->value_roots; c->value_roots = root;
    return fail(c,HA_OK);
}

static int sequence_bytes(const HaType *type, int32_t length, size_t *bytes)
{
    if (length < 0 || !type->element_bytes) return 0;
    size_t extra = type->kind == HA_TYPE_STRING ? 2u : 0u;
    if ((size_t)length > (SIZE_MAX - type->object_bytes - extra) / type->element_bytes) return 0;
    *bytes = type->object_bytes + (size_t)length * type->element_bytes + extra;
    return 1;
}

static HaStatus mark(HaContext *c, HaObject *object, HaBlock **work)
{
    if (!object) return HA_OK;
    if (external_object(c, object)) return HA_OK;
    HaBlock *b = find_object(c, object);
    if (!b) return HA_INVALID_REFERENCE;
    if (!(b->flags & BLOCK_MARKED)) {
        b->flags |= BLOCK_MARKED;
        b->work_next = *work;
        *work = b;
    }
    return HA_OK;
}

static void coalesce(HaContext *c)
{
    for (HaBlock *b = c->first; b; b = b->next) {
        while (!(b->flags & BLOCK_ALLOCATED) && b->next && !(b->next->flags & BLOCK_ALLOCATED)) {
            b->capacity += header_bytes() + b->next->capacity;
            b->next = b->next->next;
        }
    }
}

HaStatus ha_collect(HaContext *c)
{
    if (!c || !c->first) return fail(c, HA_BAD_ARGUMENT);
    if (c->collecting) return fail(c, HA_BUSY);
    c->collecting = 1;
    HaStatus status = HA_OK;
    HaBlock *work = NULL;
    for (HaBlock *b = c->first; b; b = b->next) {
        b->flags &= ~BLOCK_MARKED;
        b->work_next = NULL;
    }
    /* Interned literals are context-lifetime roots, not arbitrary native pointers. */
    for (HaBlock *b = c->first; b; b = b->next) {
        if ((b->flags & BLOCK_ALLOCATED) && b->capacity >= sizeof(HaSequence) && object_of(b)->type && object_of(b)->type->abi_version == HA_RUNTIME_ABI && object_of(b)->type->kind == HA_TYPE_STRING && ((HaSequence *)object_of(b))->flags == 1u) {
            status = mark(c, object_of(b), &work);
            if (status != HA_OK) goto done;
        }
    }
    for (HaRootFrame *f = c->roots; f; f = f->previous) {
        for (size_t i = 0; i < f->count; ++i) {
            status = mark(c, f->slots[i], &work);
            if (status != HA_OK) goto done;
        }
    }
    for (HaValueRoot *root = c->value_roots; root; root = root->next) {
        if (!root->owner || root->owner->owner != c || !root->data || !valid_type(root->type) || root->type->kind != HA_TYPE_VALUE) { status = HA_INVALID_REFERENCE; goto done; }
        for (uint32_t i=0;i<root->type->reference_count;i++) {
            HaObject *value = *(HaObject **)((unsigned char *)root->data + root->type->reference_offsets[i]);
            status = mark(c,value,&work); if (status != HA_OK) goto done;
        }
    }
    for (HaHandle *h = c->handles; h; h = h->next) {
        if (h->owner != c) { status = HA_INVALID_REFERENCE; goto done; }
        status = mark(c,h->object,&work); if (status != HA_OK) goto done;
    }
    status = mark(c,(HaObject *)c->statics,&work);
    if (status != HA_OK) goto done;
    status = mark(c, c->pending_exception, &work);
    if (status != HA_OK) goto done;
    while (work) {
        HaBlock *b = work;
        work = b->work_next;
        HaObject *object = object_of(b);
        const HaType *type = object->type;
        if (!valid_type(type) || type->object_bytes > b->capacity) { status = HA_INVALID_TYPE; goto done; }
        if (type->kind != HA_TYPE_FIXED && type->kind != HA_TYPE_BOX) {
            HaSequence *sequence = (HaSequence *)object;
            size_t bytes;
            if (!sequence_bytes(type, sequence->length, &bytes) || bytes > b->capacity || (sequence->flags && !(type->kind == HA_TYPE_STRING && sequence->flags == 1u))) { status = HA_INVALID_TYPE; goto done; }
            if (type->kind == HA_TYPE_REFERENCE_ARRAY) {
                HaObject **elements = (HaObject **)ha_sequence_data_internal(sequence);
                for (int32_t i = 0; i < sequence->length; ++i) {
                    status = mark(c, elements[i], &work);
                    if (status != HA_OK) goto done;
                }
            }
        }
        if (type->kind==HA_TYPE_STRUCT_ARRAY) {
            HaSequence *sequence=(HaSequence *)object;
            for (int32_t element=0;element<sequence->length;element++)
                for (uint32_t i=0;i<type->reference_count;i++) {
                    HaObject *child=*(HaObject **)((unsigned char *)ha_sequence_data_internal(sequence)+(size_t)element*type->element_bytes+type->reference_offsets[i]);
                    status=mark(c,child,&work); if (status!=HA_OK) goto done;
                }
            continue;
        }
        for (uint32_t i = 0; i < type->reference_count; ++i) {
            HaObject *child = *(HaObject **)((unsigned char *)object + type->reference_offsets[i]);
            status = mark(c, child, &work);
            if (status != HA_OK) goto done;
        }
    }
    for (HaBlock *b = c->first; b; b = b->next) {
        if ((b->flags & BLOCK_ALLOCATED) && !(b->flags & BLOCK_MARKED)) b->flags = 0;
        else b->flags &= ~BLOCK_MARKED;
        b->work_next = NULL;
    }
    c->allocated_since_collection = 0;
    /* The sweep freed blocks anywhere, and merging removes headers. */
    for (size_t i = 0; i < HA_FREE_CLASSES; ++i) c->free_hint[i] = NULL;
    coalesce(c);
    ++c->collections;
done:
    /* An invalid root/field aborts before sweep: never free objects on a failed mark. */
    c->collecting = 0;
    return fail(c, status);
}

/* First fit: the block chosen is the first free block that is large enough, as if the search
 * started at the first block every time. Only a collection frees blocks, so between two
 * collections a free block never appears or grows, and what a search has passed stays passed:
 * for each size class the context remembers the first free block that is at least as large as
 * the smallest size of the class. A search starts there instead of walking over the live
 * objects and the holes that are too small, for every allocation. Class k holds the sizes from
 * 16 * k bytes up to the next class; the last class has no upper end. */
static unsigned size_class(size_t bytes)
{
    size_t k = bytes / 16u;
    return k < HA_FREE_CLASSES ? (unsigned)k : HA_FREE_CLASSES - 1u;
}
static HaBlock *find_space(HaContext *c, size_t bytes)
{
    unsigned k = size_class(bytes);
    size_t smallest = (size_t)k * 16u;
    HaBlock *b = c->free_hint[k] ? c->free_hint[k] : c->first, *first = NULL;
    for (; b; b = b->next) {
        if ((b->flags & BLOCK_ALLOCATED) || b->capacity < smallest) continue;
        if (!first) first = b;
        if (b->capacity >= bytes) break;
    }
    c->free_hint[k] = first;
    /* Nothing of this size lies before the block found, so nothing larger does either. */
    if (b) for (unsigned larger = k + 1; larger < HA_FREE_CLASSES; ++larger)
        if (!c->free_hint[larger] || c->free_hint[larger] < b) c->free_hint[larger] = b;
    return b;
}

static HaObject *allocate_bytes(HaContext *c, const HaType *type, size_t bytes)
{
    if (!c || !c->first) { fail(c, HA_BAD_ARGUMENT); return NULL; }
    if (c->collecting) { fail(c, HA_BUSY); return NULL; }
    /* Both callers have checked the type. */
    if (bytes > SIZE_MAX - alignment() + 1u) { fail(c, HA_OUT_OF_MEMORY); return NULL; }
    bytes = align_up(bytes);
    /* Objects do not move, so the heap is kept compact by collecting early: after an eighth of the
       arena has been allocated, not when the arena is full. Freed space near the start is then
       used again before new objects spread over the whole arena and leave no room for a large one. */
    if ((c->stress_gc || c->allocated_since_collection >= c->arena_bytes / 8u) && ha_collect(c) != HA_OK) return NULL;
    HaBlock *b = find_space(c, bytes);
    if (!b) {
        if (ha_collect(c) != HA_OK) return NULL;
        b = find_space(c, bytes);
        if (!b) { fail(c, HA_OUT_OF_MEMORY); return NULL; }
    }
    if (b->capacity - bytes >= header_bytes() + alignment()) {
        HaBlock *rest = (HaBlock *)((unsigned char *)object_of(b) + bytes);
        rest->capacity = b->capacity - bytes - header_bytes();
        rest->next = b->next;
        rest->work_next = NULL;
        rest->flags = 0;
        b->next = rest;
        b->capacity = bytes;
    }
    b->flags = BLOCK_ALLOCATED;
    b->work_next = NULL;
    HaObject *object = object_of(b);
    /* Payload address and capacity are multiples of the heap alignment, so whole words are cleared. */
    for (size_t *word = (size_t *)(void *)object, *end = (size_t *)(void *)((unsigned char *)object + b->capacity); word < end; ++word) *word = 0;
    object->type = type;
    ++c->allocations;
    c->allocated_since_collection += header_bytes() + b->capacity;
    fail(c, HA_OK);
    return object;
}

HaObject *ha_alloc(HaContext *c, const HaType *type)
{
    if (!type || type->abi_version != HA_RUNTIME_ABI) { fail(c, HA_ABI_MISMATCH); return NULL; }
    if ((type->kind != HA_TYPE_FIXED && type->kind != HA_TYPE_BOX) || !valid_type(type)) { fail(c, HA_INVALID_TYPE); return NULL; }
    return allocate_bytes(c, type, type->object_bytes);
}

HaSequence *ha_sequence_new_internal(HaContext *c, const HaType *type, int32_t length)
{
    if (!valid_type(type) || type->kind == HA_TYPE_FIXED || type->kind == HA_TYPE_VALUE || type->kind == HA_TYPE_BOX) { fail(c, HA_INVALID_TYPE); return NULL; }
    size_t bytes;
    if (!sequence_bytes(type, length, &bytes)) { fail(c, length < 0 ? HA_BAD_ARGUMENT : HA_OUT_OF_MEMORY); return NULL; }
    HaSequence *array = (HaSequence *)allocate_bytes(c, type, bytes);
    if (array) array->length = length;
    return array;
}

HaSequence *ha_array_new(HaContext *c, const HaType *type, int32_t length)
{
    if (!type || type->abi_version != HA_RUNTIME_ABI) { fail(c, HA_ABI_MISMATCH); return NULL; }
    if (!type || (type->kind != HA_TYPE_VALUE_ARRAY && type->kind != HA_TYPE_REFERENCE_ARRAY && type->kind != HA_TYPE_STRUCT_ARRAY)) { fail(c, HA_INVALID_TYPE); return NULL; }
    return ha_sequence_new_internal(c, type, length);
}

static int valid_sequence(HaContext *c, HaSequence *sequence)
{
    if (!c || !c->first || !sequence) { fail(c, HA_BAD_ARGUMENT); return 0; }
    if (sequence == &c->oom_message.sequence) return 1;
    HaBlock *b = find_object(c, (HaObject *)sequence);
    if (!b || b->capacity < sizeof(HaSequence)) { fail(c, HA_INVALID_REFERENCE); return 0; }
    const HaType *type = sequence->header.type;
    size_t bytes;
    if (!valid_type(type) || type->kind == HA_TYPE_FIXED || !sequence_bytes(type, sequence->length, &bytes) || bytes > b->capacity || (sequence->flags && !(type->kind == HA_TYPE_STRING && sequence->flags == 1u))) { fail(c, HA_INVALID_TYPE); return 0; }
    return 1;
}

int32_t ha_sequence_length(HaContext *c, HaSequence *sequence)
{
    if (!valid_sequence(c, sequence)) return -1;
    fail(c, HA_OK); return sequence->length;
}

void *ha_array_at(HaContext *c, HaSequence *array, int32_t index, uint32_t element_bytes, uint32_t references)
{
    if (!valid_sequence(c, array)) return NULL;
    const HaType *type = array->header.type;
    if ((type->kind != HA_TYPE_VALUE_ARRAY && type->kind != HA_TYPE_REFERENCE_ARRAY && type->kind != HA_TYPE_STRUCT_ARRAY) || type->element_bytes != element_bytes || (type->kind == HA_TYPE_REFERENCE_ARRAY) != (references != 0)) { fail(c, HA_INVALID_TYPE); return NULL; }
    if (index < 0 || index >= array->length) { fail(c, HA_INDEX_OUT_OF_RANGE); return NULL; }
    fail(c, HA_OK); return (unsigned char *)ha_sequence_data_internal(array) + (size_t)index * element_bytes;
}

static HaLiteralSlot *literal_slot(HaContext *c, const uint16_t *chars)
{
    return &c->literal_cache[(uint32_t)(((uintptr_t)chars >> 1) * 2654435761u) >> 27];
}

HaSequence *ha_literal_find_internal(HaContext *c, const uint16_t *chars, int32_t length)
{
    if (!c || !c->first || length < 0 || (!chars && length)) { fail(c, HA_BAD_ARGUMENT); return NULL; }
    /* A literal is looked up every time the program uses it. The slot is checked by content, so a
       caller that reuses one buffer for different text is still answered correctly. */
    HaLiteralSlot *slot = literal_slot(c, chars);
    if (slot->string && slot->chars == chars && slot->string->length == length) {
        const uint16_t *data = (const uint16_t *)(slot->string + 1);
        int32_t i = 0;
        while (i < length && data[i] == chars[i]) ++i;
        if (i == length) { fail(c, HA_OK); return slot->string; }
    }
    for (HaBlock *b = c->first; b; b = b->next) {
        if (!(b->flags & BLOCK_ALLOCATED) || b->capacity < sizeof(HaSequence)) continue;
        HaSequence *s = (HaSequence *)object_of(b);
        if (!s->header.type || s->header.type->abi_version != HA_RUNTIME_ABI || s->header.type->kind != HA_TYPE_STRING || s->flags != 1u) continue;
        if (!valid_sequence(c, s)) return NULL;
        if (s->length != length) continue;
        const uint16_t *data = (const uint16_t *)(s + 1);
        int32_t i = 0;
        while (i < length && data[i] == chars[i]) ++i;
        if (i == length) { slot->chars = chars; slot->string = s; fail(c, HA_OK); return s; }
    }
    fail(c, HA_OK); return NULL;
}

HaStatus ha_array_initialize(HaContext *c, HaSequence *array, const unsigned char *data, int32_t bytes)
{
    if (!valid_sequence(c, array)) return c ? c->status : HA_BAD_ARGUMENT;
    if (array->header.type->kind != HA_TYPE_VALUE_ARRAY || bytes < 0 || (!data && bytes) ||
        (size_t)bytes != (size_t)array->length * array->header.type->element_bytes) return fail(c, HA_BAD_ARGUMENT);
    unsigned char *destination = (unsigned char *)ha_sequence_data_internal(array);
    for (int32_t i = 0; i < bytes; ++i) destination[i] = data[i];
    return fail(c, HA_OK);
}

HaStatus ha_heap_stats(HaContext *c, HaHeapStats *stats)
{
    if (!c || !c->first || !stats) return fail(c, HA_BAD_ARGUMENT);
    if (c->collecting) return fail(c, HA_BUSY);
    stats->arena_bytes = c->arena_bytes;
    stats->objects = 0;
    stats->allocated_payload_bytes = 0;
    stats->free_payload_bytes = 0;
    stats->largest_free_payload_bytes = 0;
    stats->block_overhead_bytes = 0;
    stats->collections = c->collections;
    stats->allocations = c->allocations;
    stats->literal_objects = 0;
    for (HaBlock *b = c->first; b; b = b->next) {
        stats->block_overhead_bytes += header_bytes();
        if (b->flags & BLOCK_ALLOCATED) {
            ++stats->objects;
            if (b->capacity >= sizeof(HaSequence) && object_of(b)->type && object_of(b)->type->abi_version == HA_RUNTIME_ABI && object_of(b)->type->kind == HA_TYPE_STRING && ((HaSequence *)object_of(b))->flags == 1u) ++stats->literal_objects;
            stats->allocated_payload_bytes += b->capacity;
        } else {
            stats->free_payload_bytes += b->capacity;
            if (b->capacity > stats->largest_free_payload_bytes) stats->largest_free_payload_bytes = b->capacity;
        }
    }
    return fail(c, HA_OK);
}

void *ha_unbox(HaContext *c, HaObject *object, const HaType *value_type)
{
    if (!object) { ha_exception_raise(c,HA_EX_NULL_REFERENCE); return NULL; }
    if (!ha_object_owned_internal(c,object) || object->type->kind!=HA_TYPE_BOX || object->type->base_type!=value_type) { ha_exception_raise(c,HA_EX_INVALID_CAST); return NULL; }
    return (unsigned char *)object+(object->type->element_bytes ? object->type->element_bytes : sizeof(HaObject));
}

/* Scoped Array.Copy/CopyTo byte[] support. No allocation or GC during success.
 * Validate every range before writing, and preserve memmove overlap semantics. */
void ha_array_copy(HaContext *c, HaSequence *source, int32_t si, HaSequence *destination, int32_t di, int32_t count)
{
    if (!source || !destination) { ha_exception_raise(c, HA_EX_ARGUMENT_NULL); return; }
    if (!valid_sequence(c,source) || !valid_sequence(c,destination)) { ha_exception_raise(c,HA_EX_ARGUMENT); return; }
    if (source->header.type->kind!=HA_TYPE_VALUE_ARRAY || destination->header.type->kind!=HA_TYPE_VALUE_ARRAY ||
        source->header.type->element_bytes!=1 || destination->header.type->element_bytes!=1) { ha_exception_raise(c,HA_EX_ARGUMENT); return; }
    if (si<0 || di<0 || count<0) { ha_exception_raise(c,HA_EX_ARGUMENT_RANGE); return; }
    if (si>source->length || di>destination->length || count>source->length-si || count>destination->length-di) { ha_exception_raise(c,HA_EX_ARGUMENT); return; }
    unsigned char *src=(unsigned char *)ha_sequence_data_internal(source), *dst=(unsigned char *)ha_sequence_data_internal(destination);
    if (source==destination && di>si) for (int32_t i=count;i>0;--i) dst[di+i-1]=src[si+i-1];
    else for (int32_t i=0;i<count;++i) dst[di+i]=src[si+i];
    c->status=HA_OK;
}
