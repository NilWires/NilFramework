#include "NilFrameworkApp.interop.h"
#include <stdalign.h>
typedef HaNative_NilFrameworkUserApp_Packet Packet;
extern HaCallbackRegistry hex_callback_registry;
extern int32_t hex_example_bias(void); /* Implemented in ordinary C++. */
int32_t hex_example_call(HaMarshalFrame *f,int32_t token,const Packet *value,const HaUtf8View *suffix,Packet *result) {
    Packet *input=ha_marshal_alloc(f,sizeof(*input),alignof(Packet)),*output=ha_marshal_alloc(f,sizeof(*output),alignof(Packet));
    HaUtf8View *text=ha_marshal_alloc(f,sizeof(*text),alignof(HaUtf8View));
    if(!input || !output || !text)return HA_MARSHAL_CAPACITY;
    *input=*value;input->f_Id+=hex_example_bias();*text=*suffix;
    HaCallbackValue args[2]={{.data=input},{.data=text}},answer={.data=output};
    int status=ha_callback_invoke_marshaled(&hex_callback_registry,token,f,&HA_CALLBACK_SIGNATURE_NilFrameworkUserApp_Rewrite,args,&answer);
    if(status) {
        if(status==HA_CALLBACK_EXCEPTION)ha_exception_restore(f->context,ha_callback_take_exception(f->context,token));
        return HA_MARSHAL_NATIVE;
    }
    *result=*output;return 0;
}
