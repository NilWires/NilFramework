#include "nilframework_callbacks.h"
extern HaContext hex_app_context;
extern HaCallbackRegistry hex_callback_registry;
int32_t hex_delegate_i32(int32_t token,int32_t argument,int32_t *result) {
    const HaCallbackSignature signature={HA_CALLBACK_I32,1,{HA_CALLBACK_I32,0,0,0}};
    HaCallbackValue args[HA_CALLBACK_ARGUMENTS]={{0}},output={0};
    args[0].i32=argument;
    int32_t status=ha_callback_invoke(&hex_callback_registry,token,&signature,args,&output);
    *result=output.i32;return status;
}
int32_t hex_delegate_collect(void){return ha_collect(&hex_app_context);}
