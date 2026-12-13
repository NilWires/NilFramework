#include "nilframework_callbacks.h"
#include "../../debugger/agent/native_points.h"
/* The embedding host owns/binds this registry and context before ha_entry. */
extern HaCallbackRegistry hex_callback_registry;
static int32_t cleanups;
int32_t hex_callback_transform(int32_t token,int32_t left,int32_t right,int32_t *result)
{
    const HaCallbackSignature signature={HA_CALLBACK_I32,2,{HA_CALLBACK_I32,HA_CALLBACK_I32}};
    HaCallbackValue args[2]={{.i32=left},{.i32=right}},value={0};
    HA_USB_NATIVE_POINT(ha_np_callback_before);
    int32_t status=ha_callback_invoke(&hex_callback_registry,token,&signature,args,&value);
    cleanups++; /* Native cleanup always runs; no exception crosses this frame. */
    *result=status==HA_CALLBACK_OK ? value.i32 : 0;
    HA_USB_NATIVE_POINT(ha_np_callback_after);
    return status;
}
int32_t hex_callback_collect(void) { return ha_collect(hex_callback_registry.owner); }
int32_t hex_callback_cleanups(void) { return cleanups; }
