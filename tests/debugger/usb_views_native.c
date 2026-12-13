#include <stdint.h>
#include "native_points.h"
__attribute__((noinline)) int32_t hex_debug_views_barrier(int32_t value)
{
    volatile int32_t retained=value;
    HA_USB_NATIVE_POINT(ha_np_views_retained);
    return retained+1;
}
