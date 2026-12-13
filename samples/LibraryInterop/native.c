#include "LibraryInterop.interop.h"
#include "../../debugger/agent/native_points.h"
#include <stdalign.h>
typedef HaNative_NilFramework_Samples_Libraries_Reading Reading;
extern HaCallbackRegistry hex_callback_registry;
volatile int32_t hex_marshal_contract_line;
int32_t hex_library_roundtrip(HaMarshalFrame *f,int32_t token,const Reading *value,const HaUtf8View *suffix,Reading *result) {
    Reading *input=ha_marshal_alloc(f,sizeof(*input),alignof(Reading)),*output=ha_marshal_alloc(f,sizeof(*output),alignof(Reading)),*exported=ha_marshal_alloc(f,sizeof(*exported),alignof(Reading));
    HaUtf8View *text=ha_marshal_alloc(f,sizeof(*text),alignof(HaUtf8View));
    if(!input || !output || !exported || !text)return HA_MARSHAL_CAPACITY;
    if(!HaNative_NilFramework_Samples_Libraries_Reading_layout_valid())return HA_MARSHAL_NATIVE;
    *input=*value;input->f_Id++;*text=*suffix;
    HaCallbackValue args[2]={{.data=input},{.data=text}},answer={.data=output};
    HA_USB_NATIVE_POINT(ha_np_library_callback_before);
    int status=ha_callback_invoke_marshaled(&hex_callback_registry,token,f,&HA_CALLBACK_SIGNATURE_NilFramework_Samples_Libraries_Handler,args,&answer);
    HA_USB_NATIVE_POINT(ha_np_library_callback_after);
    if(status) {
        if(status==HA_CALLBACK_EXCEPTION)ha_exception_restore(f->context,ha_callback_take_exception(f->context,token));
        return HA_MARSHAL_NATIVE;
    }
    status=hex_library_export(f,output,text,exported);if(status)return status;
    ha_collect(f->context);*result=*exported;return 0;
}
int32_t hex_library_collect(void) {return ha_collect(hex_callback_registry.owner);}
