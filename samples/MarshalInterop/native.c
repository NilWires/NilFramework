#include "MarshalInterop.interop.h"
#include "../../debugger/agent/native_points.h"
#include <stdalign.h>
typedef HaNative_NilFramework_Samples_MarshalInterop_Message Message;
extern HaCallbackRegistry hex_callback_registry;
static int32_t cleanups;
volatile int32_t hex_marshal_contract_line;
static int text(HaMarshalFrame *f,HaUtf8View *out,const char *s,int n) {return ha_marshal_utf8(f,out,(const uint8_t *)s,n);}
static int append(HaMarshalFrame *f,HaUtf8View *out,const HaUtf8View *a,const HaUtf8View *b) {
    int32_t x=a->length<0 ? 0 : a->length,y=b->length<0 ? 0 : b->length;
    if(x>INT32_MAX-y)return HA_MARSHAL_CAPACITY;
    uint8_t *p=ha_marshal_alloc(f,(uint32_t)(x+y),1);if(!p && x+y)return HA_MARSHAL_CAPACITY;
    for(int32_t i=0;i<x;i++)p[i]=a->data[i];
    for(int32_t i=0;i<y;i++)p[x+i]=b->data[i];
    out->data=p;out->length=x+y;return 0;
}
int32_t hex_marshal_echo(HaMarshalFrame *frame,const Message *input,const HaUtf8View *suffix,Message *result) {
    if(!HaNative_NilFramework_Samples_MarshalInterop_Message_layout_valid() || !HaNative_NilFramework_Samples_MarshalInterop_Point_layout_valid())return HA_MARSHAL_NATIVE;
    ha_collect(frame->context);
    *result=*input;result->f_Id++;result->f_Position.f_Y++;result->f_Position.f_Enabled=0;
    result->f_Position.f_Marker++;result->f_Position.f_Delta--;result->f_Position.f_Letter=0x03a9;
    result->f_Position.f_Small--;result->f_Position.f_Count++;result->f_Position.f_Flags++;result->f_Position.f_Wide++;result->f_Position.f_Gain*=2;
    return append(frame,&result->f_Label,&input->f_Label,suffix);
}
int32_t hex_marshal_update(HaMarshalFrame *f,Message *value,HaUtf8View *s,Message *other,HaUtf8View *result) {
    value->f_Id+=10;*other=*value;
    int status=text(f,&value->f_Label,"updated",7);if(status)return status;
    status=text(f,s,"copied",6);if(status)return status;
    status=text(f,&other->f_Label,"other",5);if(status)return status;
    status=text(f,&other->f_Tail,"rooted",6);if(status)return status;
    return text(f,result,"returned",8);
}
int32_t hex_marshal_text(HaMarshalFrame *f,const HaUtf8View *value,int32_t mode,HaUtf8View *result) {
    static const uint8_t invalid[]={0xc0,0x80};
    if(mode==1)return ha_marshal_utf8(f,result,invalid,2);
    if(mode==2){result->data=invalid;result->length=2;return 0;}
    if(mode==3)return ha_marshal_utf8(f,result,invalid,4096);
    *result=*value;return 0;
}
static int propagate(HaMarshalFrame *f,int32_t token,int status) {
    if(status==HA_CALLBACK_EXCEPTION) {HaObject *error=ha_callback_take_exception(f->context,token);ha_exception_restore(f->context,error);}
    return status ? HA_MARSHAL_NATIVE : 0;
}
int32_t hex_marshal_callback(HaMarshalFrame *f,int32_t token,const Message *value,const HaUtf8View *suffix,Message *result) {
    Message *input=ha_marshal_alloc(f,sizeof(Message),alignof(Message));
    HaUtf8View *s=ha_marshal_alloc(f,sizeof(*s),alignof(HaUtf8View));
    Message *output=ha_marshal_alloc(f,sizeof(Message),alignof(Message));
    if(!input || !s || !output)return HA_MARSHAL_CAPACITY;
    *input=*value;*s=*suffix;
    HaCallbackValue args[2]={{.data=input},{.data=s}},answer={.data=output};
    HA_USB_NATIVE_POINT(ha_np_marshal_callback_before);
    int status=ha_callback_invoke_marshaled(&hex_callback_registry,token,f,&HA_CALLBACK_SIGNATURE_NilFramework_Samples_MarshalInterop_Rewrite,args,&answer);
    cleanups++;
    HA_USB_NATIVE_POINT(ha_np_marshal_callback_after);
    if(status)return propagate(f,token,status);
    *result=*output;return 0;
}
int32_t hex_marshal_text_callback(HaMarshalFrame *f,int32_t token,const HaUtf8View *value,HaUtf8View *result) {
    HaUtf8View *input=ha_marshal_alloc(f,sizeof(*input),alignof(HaUtf8View)),*output=ha_marshal_alloc(f,sizeof(*output),alignof(HaUtf8View));
    if(!input || !output)return HA_MARSHAL_CAPACITY;
    *input=*value;HaCallbackValue arg={.data=input},answer={.data=output};
    int status=ha_callback_invoke_marshaled(&hex_callback_registry,token,f,&HA_CALLBACK_SIGNATURE_NilFramework_Samples_MarshalInterop_RewriteText,&arg,&answer);
    if(status)return propagate(f,token,status);
    *result=*output;return 0;
}
int32_t hex_marshal_failed_copyback(HaMarshalFrame *f,Message *value,HaUtf8View *s) {
    static const uint8_t invalid[]={0xed,0xa0,0x80};value->f_Id=999;
    int status=text(f,&value->f_Label,"changed",7);if(status)return status;
    return ha_marshal_utf8(f,s,invalid,3);
}
int32_t hex_marshal_alias(HaMarshalFrame *f,Message *a,Message *b) {(void)f;(void)a;(void)b;return 0;}
int32_t hex_marshal_contracts(HaMarshalFrame *f,int32_t token,int32_t *out) {
#define CHECK(x) do {if(!(x)){hex_marshal_contract_line=__LINE__;*out=__LINE__;return 0;}} while(0)
    HaUtf8View *input=ha_marshal_alloc(f,sizeof(*input),alignof(HaUtf8View)),*output=ha_marshal_alloc(f,sizeof(*output),alignof(HaUtf8View));
    CHECK(input && output);
    CHECK(!text(f,input,"ok",2));
    HaCallbackValue arg={.data=input},result={.data=output};
    const HaMarshalSignature *sig=&HA_CALLBACK_SIGNATURE_NilFramework_Samples_MarshalInterop_RewriteText;
    CHECK(ha_callback_invoke_marshaled(&hex_callback_registry,token,f,&HA_CALLBACK_SIGNATURE_NilFramework_Samples_MarshalInterop_Rewrite,&arg,&result)==HA_CALLBACK_BAD_SIGNATURE);
    HaUtf8View external={NULL,0};arg.data=&external;
    CHECK(ha_callback_invoke_marshaled(&hex_callback_registry,token,f,sig,&arg,&result)==HA_CALLBACK_BAD_ARGUMENT);arg.data=input;
    result.data=input;
    CHECK(ha_callback_invoke_marshaled(&hex_callback_registry,token,f,sig,&arg,&result)==HA_CALLBACK_BAD_ARGUMENT);result.data=output;
    HaMarshalFrame other=*f;other.context=NULL;
    CHECK(ha_callback_invoke_marshaled(&hex_callback_registry,token,&other,sig,&arg,&result)==HA_CALLBACK_BAD_ARGUMENT);
    const HaCallbackSignature numeric={0,1,{1}};
    CHECK(ha_callback_invoke(&hex_callback_registry,token,&numeric,&arg,&result)==HA_CALLBACK_BAD_SIGNATURE);
    result.data=output; /* Numeric ABI clears its result even on rejection. */
    static const uint8_t bad[]={0xf4,0x90,0x80,0x80};
    CHECK(!ha_marshal_utf8(f,input,bad,4));uint32_t used=f->used;
    CHECK(ha_callback_invoke_marshaled(&hex_callback_registry,token,f,sig,&arg,&result)==HA_CALLBACK_EXCEPTION && f->used==used);
    CHECK(!output->data && !output->length);
    HaObject *error=ha_callback_take_exception(f->context,token);CHECK(error!=NULL);
    ha_exception_restore(f->context,error);int kind=ha_exception_kind(f->context);ha_exception_clear(f->context);CHECK(kind==HA_EX_FORMAT);
    CHECK(!text(f,input,"again",5));
    CHECK(ha_callback_invoke_marshaled(&hex_callback_registry,token,f,sig,&arg,&result)==HA_CALLBACK_OK);
    CHECK(output->length==13);
    f->active++;CHECK(ha_marshal_frame_reset(f)==HA_MARSHAL_BUSY);f->active--;
    *out=0;return 0;
#undef CHECK
}
int32_t hex_marshal_collect(void) {return ha_collect(hex_callback_registry.owner);}
int32_t hex_marshal_cleanups(void) {return cleanups;}
int32_t hex_marshal_compute(HaMarshalFrame *f,int32_t token,int64_t value,double factor,const HaUtf8View *text,int64_t *result) {
    HaUtf8View *s=ha_marshal_alloc(f,sizeof(*s),alignof(HaUtf8View));if(!s)return HA_MARSHAL_CAPACITY;
    *s=*text;HaCallbackValue args[3]={{.i64=value},{.f64=factor},{.data=s}},answer={0};
    int status=ha_callback_invoke_marshaled(&hex_callback_registry,token,f,&HA_CALLBACK_SIGNATURE_NilFramework_Samples_MarshalInterop_Compute,args,&answer);
    if(status)return propagate(f,token,status);
    *result=answer.i64;return 0;
}
int32_t hex_marshal_notify(HaMarshalFrame *f,int32_t token,const Message *value,const HaUtf8View *text,int32_t count,uint64_t wide) {
    Message *input=ha_marshal_alloc(f,sizeof(*input),alignof(Message));
    HaUtf8View *s=ha_marshal_alloc(f,sizeof(*s),alignof(HaUtf8View));if(!input || !s)return HA_MARSHAL_CAPACITY;
    *input=*value;*s=*text;HaCallbackValue args[4]={{.data=input},{.data=s},{.i32=count},{.u64=wide}};
    int status=ha_callback_invoke_marshaled(&hex_callback_registry,token,f,&HA_CALLBACK_SIGNATURE_NilFramework_Samples_MarshalInterop_Notify,args,NULL);
    return propagate(f,token,status);
}
int32_t hex_marshal_numbers(HaMarshalFrame *f,int64_t *x,double *y,int32_t *z) {(void)f;(*x)++;*y*=2;*z=42;return 0;}
int32_t hex_marshal_export_bridge(HaMarshalFrame *f,const Message *value,const HaUtf8View *suffix,int32_t mode,Message *result) {
    Message *input=ha_marshal_alloc(f,sizeof(*input),alignof(Message)),*output=ha_marshal_alloc(f,sizeof(*output),alignof(Message));
    HaUtf8View *s=ha_marshal_alloc(f,sizeof(*s),alignof(HaUtf8View)),*t=ha_marshal_alloc(f,sizeof(*t),alignof(HaUtf8View));
    int64_t *scalar=ha_marshal_alloc(f,sizeof(*scalar),alignof(int64_t));
    if(!input || !output || !s || !t || !scalar)return HA_MARSHAL_CAPACITY;
    *input=*value;*s=*suffix;uint32_t checkpoint=f->used;
    int status;
    if(mode==1)status=hex_managed_fail(f,input,output);
    else if(mode==3)status=hex_managed_huge(f,t);
    else if(mode==4)status=hex_managed_invalid(f,t);
    else if(mode==2) {
#define CHECK_EXPORT(x) do {if(!(x)){hex_marshal_contract_line=__LINE__;return HA_MARSHAL_NATIVE;}} while(0)
        HaMarshalFrame wrong=*f;wrong.context=NULL;
        CHECK_EXPORT(hex_managed_transform(&wrong,input,s,output)==HA_MARSHAL_ARGUMENT);
        CHECK_EXPORT(f->used==checkpoint && !f->active && !output->f_Id);
        CHECK_EXPORT(hex_managed_transform(f,input,s,input)==HA_MARSHAL_NATIVE);
        CHECK_EXPORT(ha_exception_kind(f->context)==HA_EX_ARGUMENT && f->used==checkpoint && !f->active);
        ha_exception_clear(f->context);
        CHECK_EXPORT(!hex_managed_text(f,s,t) && t->length==s->length+7);
        CHECK_EXPORT(!ha_marshal_utf8(f,s,NULL,-1) && !hex_managed_text(f,s,t) && !t->data && t->length==-1);
        CHECK_EXPORT(!hex_managed_scalar(f,1234567890123LL,3.0,scalar) && *scalar==1234567890126LL);
        CHECK_EXPORT(!hex_managed_void(f) && !f->active);
        *result=*value;result->f_Id=700;return 0;
#undef CHECK_EXPORT
    } else status=hex_managed_transform(f,input,s,output);
    cleanups++;
    if(status) {
        if(f->used!=checkpoint || f->active)return HA_MARSHAL_NATIVE;
        return status;
    }
    ha_collect(f->context); /* Returned UTF-8 is native-owned, not a managed pointer. */
    *result=*output;return 0;
}
