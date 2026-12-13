#include "nilframework_object_clone.h"
extern const HaType ha_string_type;
/* Optional ABI-5 helper. Only object payload is copied; allocator blocks and
 * literal flags are never duplicated. The descriptor retains precise GC maps. */
HaObject *hex_object_clone(HaContext *context,HaObject *source){
 if(!context || context->pending_exception)return NULL;
 if(!source){ha_exception_raise(context,HA_EX_NULL_REFERENCE);return NULL;}
 const HaType *type=source->type;
 if(!type || type->abi_version!=HA_RUNTIME_ABI || type->object_bytes<sizeof(HaObject)){ha_exception_raise(context,HA_EX_INVALID_OPERATION);return NULL;}
 int fixed=type->kind==HA_TYPE_FIXED || type->kind==HA_TYPE_BOX;
 int sequence=type->kind==HA_TYPE_REFERENCE_ARRAY || type->kind==HA_TYPE_VALUE_ARRAY || type->kind==HA_TYPE_STRUCT_ARRAY || type->kind==HA_TYPE_STRING;
 if(!fixed && !sequence){ha_exception_raise(context,HA_EX_NOT_SUPPORTED);return NULL;}
 size_t prefix=sizeof(HaObject),bytes=type->object_bytes-prefix;int32_t length=0;
 if(type->kind==HA_TYPE_STRING && (type!=&ha_string_type || type->object_bytes!=sizeof(HaSequence) || type->element_bytes!=2)){ha_exception_raise(context,HA_EX_INVALID_OPERATION);return NULL;}
 if(sequence){
  if(type->object_bytes<sizeof(HaSequence) || type->element_bytes==0){ha_exception_raise(context,HA_EX_INVALID_OPERATION);return NULL;}
  length=((HaSequence*)source)->length;
  if(length<0 || (size_t)length>(SIZE_MAX-type->object_bytes)/type->element_bytes){ha_exception_raise(context,HA_EX_INVALID_OPERATION);return NULL;}
  prefix=type->object_bytes;bytes=(size_t)length*type->element_bytes;
 }
 HaObject *slots[1]={source};HaRootFrame frame={0};
 if(ha_roots_push(context,&frame,slots,1)!=HA_OK){ha_exception_raise_status(context,0);return NULL;}
 HaObject *copy=fixed?ha_alloc(context,type):type->kind==HA_TYPE_STRING?(HaObject*)ha_string_repeat(context,0,length?length:1):(HaObject*)ha_array_new(context,type,length);
 if(copy && type->kind==HA_TYPE_STRING)((HaSequence*)copy)->length=length;
 if(copy){unsigned char *to=(unsigned char*)copy;const unsigned char *from=(const unsigned char*)slots[0];for(size_t i=0;i<bytes;i++)to[prefix+i]=from[prefix+i];}
 if(ha_roots_pop(context,&frame)!=HA_OK){ha_exception_raise_status(context,0);return NULL;}
 if(!copy)ha_exception_raise_status(context,0);
 return copy;
}
