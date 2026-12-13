#include <stdint.h>
#include "../../debugger/agent/native_points.h"

static __attribute__((noinline)) int32_t twice(int32_t value)
{
    int32_t doubled = value * 2;
    HA_USB_NATIVE_POINT(ha_np_mixed_twice_result);
    return doubled;
}

int32_t hex_mixed_transform(int32_t left, int32_t right)
{
    int32_t sum = left + right;
    struct { int32_t sum; double voltage; } point = {sum, 1.25};
    HA_USB_NATIVE_POINT(ha_np_mixed_sum);
    int32_t result = twice(point.sum);
    HA_USB_NATIVE_POINT(ha_np_mixed_return);
    return result;
}
