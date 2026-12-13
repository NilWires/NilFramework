/* Object ownership checks must not scale with the number of heap blocks.
 * Runs on a CPU model under an instruction budget; no timing is involved. */
#include "nilframework_runtime.h"
#include <stdalign.h>

#define CHECK(x) do { if (!(x)) return __LINE__; } while (0)
enum { OBJECTS = 600, READS = 20000 };
static const HaType leaf = {HA_RUNTIME_ABI, sizeof(HaObject), 0, NULL, HA_TYPE_FIXED, 0, NULL};
static const HaType references = {HA_RUNTIME_ABI, sizeof(HaSequence), 0, NULL, HA_TYPE_REFERENCE_ARRAY, sizeof(HaObject *), NULL};
extern const HaType ha_string_type;

int run_lookup_cost(void)
{
    alignas(max_align_t) static unsigned char arena[32768];
    static const uint16_t text[] = {'l', 'o', 'o', 'k', 'u', 'p'};
    HaContext c;
    HaRootFrame frame = {0};
    HaObject *slots[2] = {NULL, NULL};
    CHECK(ha_context_init(&c, arena, sizeof(arena)) == HA_OK);
    CHECK(ha_roots_push(&c, &frame, slots, 2) == HA_OK);
    HaSequence *table = ha_array_new(&c, &references, OBJECTS);
    CHECK(table);
    slots[0] = &table->header;
    for (int i = 0; i < OBJECTS; i++) {
        HaObject *object = ha_alloc(&c, &leaf);
        CHECK(object);
        ((HaObject **)(table + 1))[i] = object;
    }
    /* Allocated last: the farthest block from the start of the arena. */
    HaSequence *string = ha_string_literal(&c, text, 6);
    CHECK(string);
    slots[1] = &string->header;
    int32_t sum = 0;
    for (int i = 0; i < READS; i++) sum += ha_string_char(&c, string, i % 6) + ha_sequence_length(&c, string);
    CHECK(sum == READS / 6 * ('l' + 'o' + 'o' + 'k' + 'u' + 'p') + (READS % 6 >= 1 ? 'l' : 0) + (READS % 6 >= 2 ? 'o' : 0) + READS * 6);
    /* A full collection marks every object once. */
    CHECK(ha_collect(&c) == HA_OK);
    HaHeapStats stats;
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == OBJECTS + 2);
    CHECK(ha_roots_pop(&c, &frame) == HA_OK);
    return 0;
}
