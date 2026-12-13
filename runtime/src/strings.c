#include "runtime_internal.h"

const HaType ha_string_type = { HA_RUNTIME_ABI, sizeof(HaSequence), 0, NULL, HA_TYPE_STRING, 2, NULL };
static const HaType char_array_type = { HA_RUNTIME_ABI, sizeof(HaSequence), 0, NULL, HA_TYPE_VALUE_ARRAY, 2, NULL };

static int is_string(HaContext *c, HaSequence *s)
{
    if (ha_sequence_length(c, s) < 0) return 0;
    if (s->header.type->kind != HA_TYPE_STRING) { c->status = HA_INVALID_TYPE; return 0; }
    return 1;
}

HaSequence *ha_string_literal(HaContext *c, const uint16_t *chars, int32_t length)
{
    HaSequence *s = ha_literal_find_internal(c, chars, length);
    if (!c || c->status != HA_OK || s) return s;
    s = ha_sequence_new_internal(c, &ha_string_type, length);
    if (!s) return NULL;
    uint16_t *data = (uint16_t *)(s + 1);
    for (int32_t i = 0; i < length; ++i) data[i] = chars[i];
    s->flags = 1u; /* Literal lifetime is the context lifetime. */
    return s;
}

HaSequence *ha_string_repeat(HaContext *c, int32_t character, int32_t count)
{
    if (count == 0) return ha_string_literal(c, NULL, 0);
    HaSequence *s = ha_sequence_new_internal(c, &ha_string_type, count);
    if (!s) return NULL;
    uint16_t *data = (uint16_t *)(s + 1);
    for (int32_t i = 0; i < count; ++i) data[i] = (uint16_t)character;
    return s;
}

HaSequence *ha_string_from_chars(HaContext *c, HaSequence *array, int32_t start, int32_t length)
{
    if (ha_sequence_length(c, array) < 0) return NULL;
    if (array->header.type->kind != HA_TYPE_VALUE_ARRAY || array->header.type->element_bytes != 2) { c->status = HA_INVALID_TYPE; return NULL; }
    if (start < 0 || length < 0 || start > array->length || length > array->length - start) { c->status = HA_INDEX_OUT_OF_RANGE; return NULL; }
    if (length == 0) return ha_string_literal(c, NULL, 0);
    HaObject *root = &array->header;
    HaRootFrame frame = {0};
    if (ha_roots_push(c, &frame, &root, 1) != HA_OK) return NULL;
    HaSequence *s = ha_sequence_new_internal(c, &ha_string_type, length);
    if (s) {
        uint16_t *out = (uint16_t *)(s + 1);
        const uint16_t *in = (const uint16_t *)(array + 1);
        for (int32_t i = 0; i < length; ++i) out[i] = in[start + i];
    }
    HaStatus status = c->status;
    ha_roots_pop(c, &frame); c->status = status;
    return s;
}

HaSequence *ha_string_from_array(HaContext *c, HaSequence *array)
{
    int32_t length = ha_sequence_length(c, array);
    return length < 0 ? NULL : ha_string_from_chars(c, array, 0, length);
}

HaSequence *ha_string_to_array(HaContext *c, HaSequence *source, int32_t start, int32_t length)
{
    if (!is_string(c, source)) return NULL;
    if (start < 0 || length < 0 || start > source->length || length > source->length - start) { c->status = HA_INDEX_OUT_OF_RANGE; return NULL; }
    HaObject *root = &source->header;
    HaRootFrame frame = {0};
    if (ha_roots_push(c, &frame, &root, 1) != HA_OK) return NULL;
    HaSequence *array = ha_array_new(c, &char_array_type, length);
    if (array) {
        uint16_t *out = (uint16_t *)(array + 1);
        const uint16_t *in = (const uint16_t *)(source + 1);
        for (int32_t i = 0; i < length; ++i) out[i] = in[start + i];
    }
    HaStatus status = c->status;
    ha_roots_pop(c, &frame); c->status = status;
    return array;
}

static HaSequence *concat(HaContext *c, HaSequence **parts, size_t count)
{
    int32_t length = 0;
    HaObject *roots[4] = { NULL, NULL, NULL, NULL };
    HaSequence *only = NULL;
    for (size_t i = 0; i < count; ++i) {
        if (!parts[i]) continue;
        if (!is_string(c, parts[i])) return NULL;
        if (parts[i]->length > INT32_MAX - length) { c->status = HA_OUT_OF_MEMORY; return NULL; }
        if (parts[i]->length) only = parts[i];
        length += parts[i]->length;
        roots[i] = &parts[i]->header;
    }
    if (length == 0) return ha_string_literal(c, NULL, 0);
    if (only && only->length == length) return only;
    HaRootFrame frame = {0};
    if (ha_roots_push(c, &frame, roots, count) != HA_OK) return NULL;
    HaSequence *s = ha_sequence_new_internal(c, &ha_string_type, length);
    if (s) {
        uint16_t *out = (uint16_t *)(s + 1);
        int32_t position = 0;
        for (size_t i = 0; i < count; ++i) if (parts[i]) {
            const uint16_t *in = (const uint16_t *)(parts[i] + 1);
            for (int32_t j = 0; j < parts[i]->length; ++j) out[position++] = in[j];
        }
    }
    HaStatus status = c->status;
    ha_roots_pop(c, &frame); c->status = status;
    return s;
}

HaSequence *ha_string_concat2(HaContext *c, HaSequence *a, HaSequence *b) { HaSequence *parts[] = {a,b}; return concat(c, parts, 2); }
HaSequence *ha_string_concat3(HaContext *c, HaSequence *a, HaSequence *b, HaSequence *d) { HaSequence *parts[] = {a,b,d}; return concat(c, parts, 3); }
HaSequence *ha_string_concat4(HaContext *c, HaSequence *a, HaSequence *b, HaSequence *d, HaSequence *e) { HaSequence *parts[] = {a,b,d,e}; return concat(c, parts, 4); }

HaSequence *ha_string_substring(HaContext *c, HaSequence *source, int32_t start, int32_t length)
{
    if (!is_string(c, source)) return NULL;
    if (start < 0 || length < 0 || start > source->length || length > source->length - start) { c->status = HA_INDEX_OUT_OF_RANGE; return NULL; }
    if (length == 0) return ha_string_literal(c, NULL, 0);
    if (start == 0 && length == source->length) return source;
    HaObject *root = &source->header;
    HaRootFrame frame = {0};
    if (ha_roots_push(c, &frame, &root, 1) != HA_OK) return NULL;
    HaSequence *s = ha_sequence_new_internal(c, &ha_string_type, length);
    if (s) {
        uint16_t *out = (uint16_t *)(s + 1);
        const uint16_t *in = (const uint16_t *)(source + 1);
        for (int32_t i = 0; i < length; ++i) out[i] = in[start + i];
    }
    HaStatus status = c->status;
    ha_roots_pop(c, &frame); c->status = status;
    return s;
}

int32_t ha_string_char(HaContext *c, HaSequence *s, int32_t index)
{
    if (!is_string(c, s)) return -1;
    if (index < 0 || index >= s->length) { c->status = HA_INDEX_OUT_OF_RANGE; return -1; }
    return ((const uint16_t *)(s + 1))[index];
}

int32_t ha_string_equals(HaContext *c, HaSequence *a, HaSequence *b)
{
    if (!c) return -1;
    if ((a && !is_string(c, a)) || (b && !is_string(c, b))) return -1;
    c->status = HA_OK;
    if (a == b) return 1;
    if (!a || !b || a->length != b->length) return 0;
    const uint16_t *x = (const uint16_t *)(a + 1), *y = (const uint16_t *)(b + 1);
    for (int32_t i = 0; i < a->length; ++i) if (x[i] != y[i]) return 0;
    return 1;
}

int32_t ha_string_is_null_or_empty(HaContext *c, HaSequence *s)
{
    if (!c) return -1;
    if (!s) { c->status = HA_OK; return 1; }
    if (!is_string(c, s)) return -1;
    return s->length == 0;
}

/* Invariant decimal Int32.ToString for the source compatibility profile. */
HaSequence *ha_int32_string(HaContext *c, int32_t value)
{
    uint16_t reversed[11]; int32_t count=0;
    uint32_t magnitude=value<0 ? (uint32_t)(-(value+1))+1u : (uint32_t)value;
    do { reversed[count++]=(uint16_t)('0'+magnitude%10u); magnitude/=10u; } while (magnitude);
    if (value<0) reversed[count++]='-';
    HaSequence *result=ha_string_repeat(c,0,count);
    if (result) { uint16_t *data=(uint16_t *)(result+1); for (int32_t i=0;i<count;i++) data[i]=reversed[count-i-1]; }
    return result;
}
