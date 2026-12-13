#include <stdint.h>
#include "nilframework_callbacks.h"
extern HaCallbackRegistry hex_callback_registry;

int32_t my_add(int32_t left, int32_t right) { return left + right; }

/* The same call made from C, through a pointer so that the compiler cannot inline it. */
int32_t my_add_loop(int32_t count)
{
    int32_t (*volatile call)(int32_t, int32_t) = my_add;
    int32_t sum = 0;
    for (int32_t i = 0; i < count; i++) sum = call(sum, i);
    return sum;
}

int32_t my_sum(const uint8_t *data, int32_t count)
{
    int32_t sum = 0;
    for (int32_t i = 0; i < count; i++) sum += data[i];
    return sum;
}

/* Calls the managed delegate behind `token`. */
int32_t my_transform(int32_t token, int32_t left, int32_t right, int32_t *result)
{
    const HaCallbackSignature signature = { HA_CALLBACK_I32, 2, { HA_CALLBACK_I32, HA_CALLBACK_I32 } };
    HaCallbackValue args[2] = { { .i32 = left }, { .i32 = right } }, value = { 0 };
    int32_t status = ha_callback_invoke(&hex_callback_registry, token, &signature, args, &value);
    *result = status == HA_CALLBACK_OK ? value.i32 : 0;
    return status;
}
