#include "nilframework_runtime.h"
#include <stdalign.h>

#define CHECK(condition) do { if (!(condition)) return __LINE__; } while (0)

typedef struct Node {
    HaObject header;
    int32_t value;
    HaObject *left;
    HaObject *right;
} Node;

static const uint32_t node_refs[] = { offsetof(Node, left), offsetof(Node, right) };
static const HaType node_type = { HA_RUNTIME_ABI, sizeof(Node), 2, node_refs, HA_TYPE_FIXED, 0, NULL };
static const HaType leaf_type = { HA_RUNTIME_ABI, sizeof(HaObject) + sizeof(int32_t), 0, NULL, HA_TYPE_FIXED, 0, NULL };

static int invariant(HaContext *c)
{
    HaHeapStats s;
    if (ha_heap_stats(c, &s) != HA_OK) return 0;
    return s.allocated_payload_bytes + s.free_payload_bytes + s.block_overhead_bytes == s.arena_bytes;
}

static int graph_and_roots(void)
{
    alignas(max_align_t) static unsigned char arena[4096];
    HaContext c;
    HaObject *slots[2] = { NULL, NULL };
    HaRootFrame frame = {0};
    CHECK(ha_context_init(&c, arena, sizeof(arena)) == HA_OK);
    CHECK(ha_roots_push(&c, &frame, slots, 2) == HA_OK);
    c.stress_gc = 1;
    Node *a = (Node *)ha_alloc(&c, &node_type);
    CHECK(a && !a->left && !a->right && a->value == 0);
    slots[0] = &a->header;
    a->value = 123;
    Node *b = (Node *)ha_alloc(&c, &node_type);
    CHECK(b);
    a->left = &b->header;
    b->left = &a->header; /* Cycle; only a is a root. */
    b->value = 456;
    Node *shared = (Node *)ha_alloc(&c, &node_type);
    CHECK(shared);
    a->right = &shared->header;
    b->right = &shared->header;
    HaObject *original = slots[0];
    CHECK(ha_collect(&c) == HA_OK);
    HaHeapStats stats;
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == 3);
    CHECK(slots[0] == original && a->value == 123 && b->value == 456);
    CHECK(invariant(&c));
    slots[0] = NULL;
    CHECK(ha_collect(&c) == HA_OK);
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == 0);
    CHECK(stats.largest_free_payload_bytes == sizeof(arena) - ha_block_overhead());
    CHECK(ha_roots_pop(&c, &frame) == HA_OK);
    return 0;
}

static int nested_frames(void)
{
    alignas(max_align_t) static unsigned char arena[2048], other_arena[256];
    HaContext c, other;
    HaObject *outer_slot = NULL, *inner_slot = NULL;
    HaRootFrame outer = {0}, inner = {0};
    CHECK(ha_context_init(&c, arena, sizeof(arena)) == HA_OK);
    CHECK(ha_context_init(&other, other_arena, sizeof(other_arena)) == HA_OK);
    CHECK(ha_roots_push(&c, &outer, &outer_slot, 1) == HA_OK);
    outer_slot = ha_alloc(&c, &leaf_type);
    CHECK(outer_slot);
    CHECK(ha_roots_push(&c, &inner, &inner_slot, 1) == HA_OK);
    inner_slot = ha_alloc(&c, &leaf_type);
    CHECK(inner_slot);
    CHECK(ha_roots_push(&other, &inner, &inner_slot, 1) == HA_ROOT_ORDER);
    CHECK(ha_roots_pop(&c, &outer) == HA_ROOT_ORDER);
    CHECK(ha_roots_push(&c, &inner, &inner_slot, 1) == HA_ROOT_ORDER);
    CHECK(ha_collect(&c) == HA_OK);
    HaHeapStats stats;
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == 2);
    CHECK(ha_roots_pop(&c, &inner) == HA_OK);
    CHECK(ha_collect(&c) == HA_OK);
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == 1);
    CHECK(ha_roots_pop(&c, &outer) == HA_OK);
    CHECK(ha_collect(&c) == HA_OK);
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == 0);
    return 0;
}

static int failure_paths(void)
{
    alignas(max_align_t) static unsigned char arena[4096];
    HaContext c;
    HaRootFrame frame = {0};
    HaObject *slots[256];
    for (size_t i = 0; i < 256; ++i) slots[i] = NULL;
    CHECK(ha_context_init(&c, arena + 1, sizeof(arena) - 1) == HA_BAD_ARGUMENT);
    CHECK(ha_context_init(&c, arena, 1) == HA_BAD_ARGUMENT);
    CHECK(ha_context_init(&c, arena, sizeof(arena)) == HA_OK);
    HaType invalid = { HA_RUNTIME_ABI + 1, sizeof(Node), 0, NULL, HA_TYPE_FIXED, 0, NULL };
    CHECK(!ha_alloc(&c, &invalid) && c.status == HA_ABI_MISMATCH);
    uint32_t invalid_offset = 1;
    invalid.abi_version = HA_RUNTIME_ABI;
    invalid.reference_count = 1;
    invalid.reference_offsets = &invalid_offset;
    CHECK(!ha_alloc(&c, &invalid) && c.status == HA_INVALID_TYPE);
    CHECK(ha_roots_push(&c, &frame, slots, 256) == HA_OK);
    size_t count = 0;
    while (count < 255 && (slots[count] = ha_alloc(&c, &node_type))) ++count;
    CHECK(count > 0 && count < 255 && c.status == HA_OUT_OF_MEMORY);
    HaHeapStats stats;
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == count);
    CHECK(invariant(&c));
    for (size_t i = 0; i < count; ++i) slots[i] = NULL;
    CHECK(ha_collect(&c) == HA_OK);
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == 0);
    CHECK(ha_alloc(&c, &node_type) != NULL); /* Recover after OOM. */
    CHECK(ha_collect(&c) == HA_OK);
    CHECK(ha_roots_pop(&c, &frame) == HA_OK);
    return 0;
}

static int failed_mark_does_not_sweep(void)
{
    alignas(max_align_t) static unsigned char arena[2048];
    HaContext c;
    HaRootFrame frame = {0};
    HaObject *slots[2] = {NULL, NULL};
    CHECK(ha_context_init(&c, arena, sizeof(arena)) == HA_OK);
    CHECK(ha_roots_push(&c, &frame, slots, 2) == HA_OK);
    slots[0] = ha_alloc(&c, &node_type);
    CHECK(slots[0] && ha_alloc(&c, &node_type)); /* Second object deliberately unrooted. */
    slots[1] = (HaObject *)(arena + 1);
    CHECK(ha_collect(&c) == HA_INVALID_REFERENCE);
    HaHeapStats stats;
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == 2);
    slots[1] = NULL;
    Node *node = (Node *)slots[0];
    HaObject foreign = { &leaf_type };
    node->left = &foreign;
    CHECK(ha_collect(&c) == HA_INVALID_REFERENCE);
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == 2);
    node->left = NULL;
    CHECK(ha_collect(&c) == HA_OK);
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == 1);
    CHECK(ha_roots_pop(&c, &frame) == HA_OK);
    return 0;
}

static int fragmentation(void)
{
    alignas(max_align_t) static unsigned char arena[2048];
    HaContext c;
    HaRootFrame frame = {0};
    HaObject *slots[16];
    for (size_t i = 0; i < 16; ++i) slots[i] = NULL;
    CHECK(ha_context_init(&c, arena, sizeof(arena)) == HA_OK);
    CHECK(ha_roots_push(&c, &frame, slots, 16) == HA_OK);
    for (size_t i = 0; i < 16; ++i) { slots[i] = ha_alloc(&c, &node_type); CHECK(slots[i]); }
    for (size_t i = 1; i < 16; i += 2) slots[i] = NULL;
    CHECK(ha_collect(&c) == HA_OK);
    HaHeapStats stats;
    CHECK(ha_heap_stats(&c, &stats) == HA_OK);
    CHECK(stats.free_payload_bytes > stats.largest_free_payload_bytes);
    HaType large = { HA_RUNTIME_ABI, (uint32_t)(stats.largest_free_payload_bytes + ha_heap_alignment()), 0, NULL, HA_TYPE_FIXED, 0, NULL };
    CHECK(!ha_alloc(&c, &large) && c.status == HA_OUT_OF_MEMORY);
    for (size_t i = 0; i < 16; ++i) slots[i] = NULL;
    CHECK(ha_collect(&c) == HA_OK);
    CHECK(ha_alloc(&c, &large));
    CHECK(invariant(&c));
    CHECK(ha_roots_pop(&c, &frame) == HA_OK);
    return 0;
}

static int deep_graph(void)
{
    alignas(max_align_t) static unsigned char arena[65536];
    HaContext c;
    HaRootFrame frame = {0};
    HaObject *root = NULL;
    CHECK(ha_context_init(&c, arena, sizeof(arena)) == HA_OK);
    CHECK(ha_roots_push(&c, &frame, &root, 1) == HA_OK);
    for (int i = 0; i < 500; ++i) {
        Node *next = (Node *)ha_alloc(&c, &node_type);
        CHECK(next);
        next->left = root;
        next->value = i;
        root = &next->header;
    }
    CHECK(ha_collect(&c) == HA_OK);
    Node *node = (Node *)root;
    for (int i = 499; i >= 0; --i) { CHECK(node && node->value == i); node = (Node *)node->left; }
    CHECK(!node);
    HaHeapStats stats;
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == 500);
    root = NULL;
    CHECK(ha_collect(&c) == HA_OK);
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == 0);
    CHECK(invariant(&c));
    return 0;
}

static uint32_t random_next(uint32_t *state)
{
    uint32_t x = *state;
    x ^= x << 13;
    x ^= x >> 17;
    x ^= x << 5;
    return *state = x;
}

static int random_graphs(void)
{
    alignas(max_align_t) static unsigned char arena[8192];
    uint32_t random = 0x8162354u;
    for (int round = 0; round < 64; ++round) {
        HaContext c;
        HaRootFrame frame = {0};
        HaObject *slots[32];
        Node *nodes[32];
        int edges[32][2], expected[32];
        for (int i = 0; i < 32; ++i) { slots[i] = NULL; expected[i] = 0; }
        CHECK(ha_context_init(&c, arena, sizeof(arena)) == HA_OK);
        CHECK(ha_roots_push(&c, &frame, slots, 32) == HA_OK);
        c.stress_gc = 1;
        for (int i = 0; i < 32; ++i) {
            nodes[i] = (Node *)ha_alloc(&c, &node_type);
            CHECK(nodes[i]);
            slots[i] = &nodes[i]->header;
            nodes[i]->value = round * 100 + i;
        }
        for (int i = 0; i < 32; ++i) {
            edges[i][0] = (int)(random_next(&random) & 31u);
            edges[i][1] = (int)(random_next(&random) & 31u);
            nodes[i]->left = &nodes[edges[i][0]]->header;
            nodes[i]->right = &nodes[edges[i][1]]->header;
        }
        for (int i = 0; i < 32; ++i) slots[i] = NULL;
        for (int i = 0; i < 4; ++i) {
            int index = (int)(random_next(&random) & 31u);
            slots[i] = &nodes[index]->header;
            expected[index] = 1;
        }
        /* Independent fixed-point reachability over integer indices. */
        for (int pass = 0; pass < 32; ++pass)
            for (int i = 0; i < 32; ++i)
                if (expected[i]) { expected[edges[i][0]] = 1; expected[edges[i][1]] = 1; }
        CHECK(ha_collect(&c) == HA_OK);
        size_t live = 0;
        for (int i = 0; i < 32; ++i) if (expected[i]) {
            CHECK(nodes[i]->value == round * 100 + i);
            CHECK(nodes[i]->left == &nodes[edges[i][0]]->header);
            CHECK(nodes[i]->right == &nodes[edges[i][1]]->header);
            ++live;
        }
        HaHeapStats stats;
        CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == live);
        CHECK(invariant(&c));
        for (int i = 0; i < 32; ++i) slots[i] = NULL;
        CHECK(ha_collect(&c) == HA_OK);
        CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == 0);
        CHECK(ha_roots_pop(&c, &frame) == HA_OK);
    }
    return 0;
}

extern void *memset(void *, int, size_t);
extern void *memcpy(void *restrict, const void *restrict, size_t);
extern void *memmove(void *, const void *, size_t);
extern int memcmp(const void *, const void *, size_t);

static int memory_support(void)
{
    unsigned char a[16], b[16];
    CHECK(memset(a, 0xff, sizeof(a)) == a);
    for (int i = 0; i < 16; ++i) CHECK(a[i] == 255);
    for (int i = 0; i < 16; ++i) a[i] = (unsigned char)i;
    CHECK(memcpy(b, a, sizeof(a)) == b && memcmp(a, b, sizeof(a)) == 0);
    CHECK(memmove(a + 2, a, 14) == a + 2);
    for (int i = 2; i < 16; ++i) CHECK(a[i] == i - 2);
    CHECK(memmove(a, a + 2, 14) == a);
    for (int i = 0; i < 14; ++i) CHECK(a[i] == i);
    CHECK(memmove(a, a, 16) == a);
    CHECK(memcmp(a, b, 0) == 0);
    a[0] = 255;
    CHECK(memcmp(a, b, 16) > 0 && memcmp(b, a, 16) < 0);
    return 0;
}

extern int run_sequence_tests(void);
extern int run_exception_tests(void);
int run_handle_tests(void);
int run_unwind_tests(void);
int run_value_tests(void);
int run_heap_tests(void)
{
    int result;
    if ((result = graph_and_roots())) return result;
    if ((result = nested_frames())) return result;
    if ((result = failure_paths())) return result;
    if ((result = failed_mark_does_not_sweep())) return result;
    if ((result = fragmentation())) return result;
    if ((result = deep_graph())) return result;
    if ((result = random_graphs())) return result;
    if ((result = memory_support())) return result;
    if ((result = run_sequence_tests())) return 10000 + result;
    if ((result = run_unwind_tests())) return 40000 + result;
    if ((result = run_value_tests())) return 50000 + result;
    if ((result = run_handle_tests())) return 30000 + result;
    if ((result = run_exception_tests())) return 20000 + result;
    return 0;
}
