#include "nilframework_runtime.h"
#include <stdalign.h>
#define CHECK(x) do { if (!(x)) return __LINE__; } while (0)

static const HaType integers = { HA_RUNTIME_ABI, sizeof(HaSequence), 0, NULL, HA_TYPE_VALUE_ARRAY, 4, NULL };
static const HaType characters = { HA_RUNTIME_ABI, sizeof(HaSequence), 0, NULL, HA_TYPE_VALUE_ARRAY, 2, NULL };
static const HaType references = { HA_RUNTIME_ABI, sizeof(HaSequence), 0, NULL, HA_TYPE_REFERENCE_ARRAY, sizeof(HaObject *), NULL };
static const HaType leaf = { HA_RUNTIME_ABI, sizeof(HaObject), 0, NULL, HA_TYPE_FIXED, 0, NULL };

int run_sequence_tests(void)
{
    alignas(max_align_t) static unsigned char arena[16384];
    HaContext c;
    HaRootFrame frame = {0};
    HaObject *slots[8] = {NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL};
    CHECK(ha_context_init(&c, arena, sizeof(arena)) == HA_OK);
    CHECK(ha_roots_push(&c, &frame, slots, 8) == HA_OK);
    c.stress_gc = 1;
    HaSequence *a = ha_array_new(&c, &integers, 4);
    CHECK(a && a->length == 4); slots[0] = &a->header;
    for (int i = 0; i < 4; ++i) { int32_t *p = (int32_t *)ha_array_at(&c, a, i, 4, 0); CHECK(p && *p == 0); *p = i + 10; }
    CHECK(!ha_array_at(&c, a, -1, 4, 0) && c.status == HA_INDEX_OUT_OF_RANGE);
    CHECK(!ha_array_at(&c, a, 4, 4, 0) && c.status == HA_INDEX_OUT_OF_RANGE);
    CHECK(!ha_array_at(&c, a, 0, 2, 0) && c.status == HA_INVALID_TYPE);
    CHECK(!ha_array_new(&c, &integers, -1) && c.status == HA_BAD_ARGUMENT);
    CHECK(!ha_array_new(&c, &integers, INT32_MAX) && c.status == HA_OUT_OF_MEMORY);
    CHECK(ha_sequence_length(&c, (HaSequence *)(arena + 1)) == -1 && c.status == HA_INVALID_REFERENCE);
    CHECK(*(int32_t *)ha_array_at(&c, a, 3, 4, 0) == 13);
    unsigned char init[16]; for (int i = 0; i < 16; ++i) init[i] = (unsigned char)i;
    CHECK(ha_array_initialize(&c, a, init, 15) == HA_BAD_ARGUMENT);
    CHECK(ha_array_initialize(&c, a, init, 16) == HA_OK);
    CHECK(((unsigned char *)(a + 1))[15] == 15);

    HaSequence *r = ha_array_new(&c, &references, 3);
    CHECK(r); slots[1] = &r->header;
    HaObject **elements = (HaObject **)(r + 1);
    CHECK(!elements[0] && !elements[1] && !elements[2]);
    elements[0] = ha_alloc(&c, &leaf); CHECK(elements[0]);
    elements[1] = &r->header; /* Self cycle. */
    CHECK(ha_collect(&c) == HA_OK);
    HaHeapStats stats;
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == 3);
    HaObject foreign = { &leaf };
    elements[2] = &foreign;
    CHECK(ha_collect(&c) == HA_INVALID_REFERENCE);
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == 3);
    elements[2] = NULL;
    r->length = INT32_MAX;
    CHECK(ha_collect(&c) == HA_INVALID_TYPE);
    r->length = 3;
    CHECK(ha_collect(&c) == HA_OK);
    /* Ownership is proven from the block header, without walking the heap:
       an aligned pointer into a live payload and a pointer to a collected
       object are both rejected, and a failed check never sweeps. */
    CHECK(ha_sequence_length(&c, (HaSequence *)(a + 1)) == -1 && c.status == HA_INVALID_REFERENCE);
    CHECK(ha_sequence_length(&c, (HaSequence *)((unsigned char *)(a + 1) + sizeof(max_align_t))) == -1 && c.status == HA_INVALID_REFERENCE);
    HaSequence *collected = ha_array_new(&c, &integers, 2);
    CHECK(collected && ha_sequence_length(&c, collected) == 2);
    CHECK(ha_collect(&c) == HA_OK);
    CHECK(ha_sequence_length(&c, collected) == -1 && c.status == HA_INVALID_REFERENCE);
    elements[2] = &collected->header;
    CHECK(ha_collect(&c) == HA_INVALID_REFERENCE);
    elements[2] = NULL;
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == 3);
    slots[0] = NULL; slots[1] = NULL;
    CHECK(ha_collect(&c) == HA_OK);
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == 0);

    static const uint16_t utf16[] = { 'A', 0, 0xd83d, 0xde80, 0xd800 };
    HaSequence *literal = ha_string_literal(&c, utf16, 5);
    CHECK(literal && ha_sequence_length(&c, literal) == 5);
    CHECK(ha_string_char(&c, literal, 1) == 0 && ha_string_char(&c, literal, 4) == 0xd800);
    CHECK(((uint16_t *)(literal + 1))[5] == 0);
    CHECK(ha_string_char(&c, literal, 5) == -1 && c.status == HA_INDEX_OUT_OF_RANGE);
    CHECK(ha_collect(&c) == HA_OK);
    CHECK(ha_string_literal(&c, utf16, 5) == literal);
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.literal_objects == 1 && stats.objects == 1);
    HaSequence *repeat = ha_string_repeat(&c, 65535, 3);
    CHECK(repeat); slots[0] = &repeat->header;
    CHECK(ha_string_char(&c, repeat, 2) == 65535);
    CHECK(!ha_array_at(&c, repeat, 0, 2, 0) && c.status == HA_INVALID_TYPE); /* Strings immutable via array API. */
    CHECK(!ha_string_repeat(&c, 0, -1) && c.status == HA_BAD_ARGUMENT);
    CHECK(!ha_string_repeat(&c, 0, INT32_MAX) && c.status == HA_OUT_OF_MEMORY);
    HaSequence *chars = ha_array_new(&c, &characters, 2);
    CHECK(chars); slots[1] = &chars->header;
    ((uint16_t *)(chars + 1))[0] = 'x'; ((uint16_t *)(chars + 1))[1] = 'y';
    HaSequence *copy = ha_string_from_array(&c, chars);
    CHECK(copy); slots[2] = &copy->header;
    ((uint16_t *)(chars + 1))[0] = 'z';
    CHECK(ha_string_char(&c, copy, 0) == 'x');
    CHECK(!ha_string_from_chars(&c, chars, 1, INT32_MAX) && c.status == HA_INDEX_OUT_OF_RANGE);
    slots[1] = NULL;
    HaSequence *slice = ha_string_substring(&c, copy, 1, 1);
    CHECK(slice); slots[3] = &slice->header;
    CHECK(ha_string_char(&c, slice, 0) == 'y');
    CHECK(ha_string_substring(&c, copy, 0, 2) == copy);
    CHECK(!ha_string_substring(&c, copy, INT32_MAX, 1) && c.status == HA_INDEX_OUT_OF_RANGE);
    CHECK(!ha_string_substring(&c, copy, 1, INT32_MAX) && c.status == HA_INDEX_OUT_OF_RANGE);
    /* Drop caller roots for inputs: the concat helper must publish its own roots. */
    slots[2] = NULL; slots[3] = NULL;
    HaSequence *joined = ha_string_concat2(&c, copy, slice);
    CHECK(joined); slots[2] = &joined->header;
    static const uint16_t xyy[] = {'x','y','y'};
    HaSequence *expected = ha_string_literal(&c, xyy, 3);
    CHECK(expected && ha_string_equals(&c, joined, expected) == 1 && joined != expected);
    CHECK(ha_string_equals(&c, joined, NULL) == 0 && ha_string_equals(&c, NULL, NULL) == 1);
    CHECK(ha_string_is_null_or_empty(&c, NULL) == 1);
    HaSequence *empty = ha_string_literal(&c, NULL, 0);
    CHECK(empty && ha_string_is_null_or_empty(&c, empty) == 1);
    CHECK(ha_string_concat4(&c, NULL, empty, joined, NULL) == joined);
    CHECK(ha_string_repeat(&c, 'q', 0) == empty);
    CHECK(ha_string_char(&c, empty, 0) == -1);
    for (int i = 0; i < 8; ++i) slots[i] = NULL;
    CHECK(ha_roots_pop(&c, &frame) == HA_OK && ha_collect(&c) == HA_OK);
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == stats.literal_objects && stats.literal_objects == 3);
    CHECK(stats.allocated_payload_bytes + stats.free_payload_bytes + stats.block_overhead_bytes == stats.arena_bytes);
    return 0;
}
