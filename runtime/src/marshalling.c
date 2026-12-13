#include "nilframework_marshalling.h"
#include <stdalign.h>
#define SCALAR(name,k,m,n,a) const HaMarshalType ha_mt_##name={k,m,n,a,0,NULL,NULL}
SCALAR(void,0,0,0,1);SCALAR(i32,1,4,4,4);SCALAR(u32,2,4,4,4);
SCALAR(i64,3,8,8,8);SCALAR(u64,4,8,8,8);SCALAR(f32,5,4,4,4);SCALAR(f64,6,8,8,8);
SCALAR(string,7,sizeof(void *),sizeof(HaUtf8View),alignof(HaUtf8View));
SCALAR(u8,9,4,1,1);SCALAR(i8,10,4,1,1);SCALAR(i16,11,4,2,2);
SCALAR(u16,12,4,2,2);SCALAR(char,13,4,2,2);SCALAR(bool,14,4,1,1);
#undef SCALAR
static void copy(void *to,const void *from,uint32_t n) { uint8_t *d=to;const uint8_t *s=from;for(uint32_t i=0;i<n;i++)d[i]=s[i]; }
static int valid(const HaMarshalType *t,unsigned depth) {
    if(!t || depth>8 || t->kind>14 || t->native_bytes>1024 || t->managed_bytes>4096 ||
       !t->native_alignment || t->native_alignment>8 || (t->native_alignment&(t->native_alignment-1)))return 0;
    if(t->kind!=HA_MARSHAL_STRUCT) {
        static const HaMarshalType *const types[]={&ha_mt_void,&ha_mt_i32,&ha_mt_u32,&ha_mt_i64,&ha_mt_u64,&ha_mt_f32,&ha_mt_f64,&ha_mt_string,NULL,&ha_mt_u8,&ha_mt_i8,&ha_mt_i16,&ha_mt_u16,&ha_mt_char,&ha_mt_bool};
        const HaMarshalType *expected=types[t->kind];
        return !t->field_count && !t->fields && !t->managed_type && t->managed_bytes==expected->managed_bytes && t->native_bytes==expected->native_bytes && t->native_alignment==expected->native_alignment;
    }
    if(!t->fields || !t->managed_type || t->managed_type->kind!=HA_TYPE_VALUE || t->managed_type->abi_version!=HA_RUNTIME_ABI || t->managed_type->object_bytes!=t->managed_bytes || !t->field_count || t->field_count>32)return 0;
    for(uint32_t i=0;i<t->field_count;i++) {
        const HaMarshalField *f=t->fields+i;
        if(!valid(f->type,depth+1) || !f->type->kind || f->managed_offset>t->managed_bytes ||
           f->type->managed_bytes>t->managed_bytes-f->managed_offset || f->native_offset>t->native_bytes ||
           f->type->native_bytes>t->native_bytes-f->native_offset || f->native_offset%f->type->native_alignment)return 0;
    }
    return 1;
}
int32_t ha_marshal_frame_init(HaMarshalFrame *f,HaContext *c,void *data,uint32_t bytes) {
    if(!f || !c || !c->first || !data || !bytes || bytes>65536 || (uintptr_t)data%8)return HA_MARSHAL_ARGUMENT;
    f->context=c;f->data=data;f->capacity=bytes;f->used=0;f->active=0;return 0;
}
int32_t ha_marshal_frame_reset(HaMarshalFrame *f) {
    if(!f || !f->context || !f->data)return HA_MARSHAL_ARGUMENT;
    if(f->active)return HA_MARSHAL_BUSY;
    f->used=0;return 0;
}
void *ha_marshal_alloc(HaMarshalFrame *f,uint32_t n,uint32_t a) {
    if(!f || !f->data || !a || a>8 || (a&(a-1)) || f->used>f->capacity || f->used>UINT32_MAX-(a-1))return NULL;
    uint32_t start=(f->used+a-1)&~(a-1);
    if(start>f->capacity || n>f->capacity-start)return NULL;
    void *p=f->data+start;for(uint32_t i=f->used;i<start+n;i++)f->data[i]=0;f->used=start+n;return p;
}
int32_t ha_marshal_contains(const HaMarshalFrame *f,const void *p,uint32_t n) {
    if(!f || !f->data || f->used>f->capacity)return 0;
    uintptr_t start=(uintptr_t)f->data,address=(uintptr_t)p;
    return address>=start && address-start<=f->used && n<=f->used-(address-start);
}
int32_t ha_marshal_utf8(HaMarshalFrame *f,HaUtf8View *out,const uint8_t *p,int32_t n) {
    if(!f || !f->context || !f->data || f->used>f->capacity || !out || n< -1 || (!p && n>0) || (n==-1 && p))return HA_MARSHAL_ARGUMENT;
    out->data=NULL;out->length=n;
    if(n<=0)return 0;
    uint8_t *data=ha_marshal_alloc(f,(uint32_t)n,1);if(!data)return HA_MARSHAL_CAPACITY;
    copy(data,p,(uint32_t)n);out->data=data;return 0;
}
int32_t ha_marshal_scope_enter(HaContext *c,HaMarshalScope *s,void *data,const HaType *type) {
    if(!s || ha_roots_push(c,&s->roots,NULL,0)!=HA_OK)return HA_MARSHAL_ARGUMENT;
    if(ha_value_root_push(c,&s->values,&s->roots,data,type)!=HA_OK) {ha_roots_pop(c,&s->roots);return HA_MARSHAL_ARGUMENT;}
    return 0;
}
void ha_marshal_scope_leave(HaContext *c,HaMarshalScope *s) { HaStatus status=c->status;ha_roots_pop(c,&s->roots);c->status=status; }
void ha_marshal_raise(HaContext *c,int32_t status) {
    if(status && !ha_exception_pending(c))ha_exception_raise(c,status==HA_MARSHAL_CAPACITY ? HA_EX_OOM : status==HA_MARSHAL_ENCODING ? HA_EX_FORMAT : status==HA_MARSHAL_ARGUMENT ? HA_EX_ARGUMENT : HA_EX_INVALID_OPERATION);
}
/* Strict Unicode conversion: reject overlong UTF-8, surrogate scalars and
 * unmatched managed UTF-16 surrogates. Lengths preserve embedded NUL. */
static int decode(const uint8_t *p,uint32_t n,uint32_t *index,uint32_t *scalar) {
    uint32_t i=*index;if(i>=n)return 0;
    uint32_t c=p[i++],need,min;
    if(c<128){*index=i;*scalar=c;return 1;}
    if(c>=0xc2 && c<=0xdf){c&=31;need=1;min=0x80;}
    else if(c>=0xe0 && c<=0xef){c&=15;need=2;min=0x800;}
    else if(c>=0xf0 && c<=0xf4){c&=7;need=3;min=0x10000;}
    else return 0;
    if(need>n-i)return 0;
    while(need--){uint32_t b=p[i++];if((b&0xc0)!=0x80)return 0;c=(c<<6)|(b&63);}
    if(c<min || c>0x10ffff || (c>=0xd800 && c<=0xdfff))return 0;
    *index=i;*scalar=c;return 1;
}
static int string_pack(HaContext *c,HaMarshalFrame *f,const void *source,HaUtf8View *out) {
    HaSequence *s;copy(&s,source,sizeof(s));out->data=NULL;out->length=-1;
    if(!s)return 0;
    int32_t n=ha_sequence_length(c,s);if(n<0 || s->header.type->kind!=HA_TYPE_STRING)return HA_MARSHAL_ARGUMENT;
    const uint16_t *chars=(const uint16_t *)(s+1);uint32_t bytes=0;
    for(int32_t i=0;i<n;i++) {
        uint32_t v=chars[i];
        if(v>=0xd800 && v<=0xdbff){if(++i>=n || chars[i]<0xdc00 || chars[i]>0xdfff)return HA_MARSHAL_ENCODING;v=0x10000+((v-0xd800)<<10)+(chars[i]-0xdc00);}
        else if(v>=0xdc00 && v<=0xdfff)return HA_MARSHAL_ENCODING;
        uint32_t extra=v<128 ? 1 : v<2048 ? 2 : v<65536 ? 3 : 4;
        if(bytes>UINT32_MAX-extra)return HA_MARSHAL_CAPACITY;
        bytes+=extra;
    }
    uint8_t *data=bytes ? ha_marshal_alloc(f,bytes,1) : NULL;if(bytes && !data)return HA_MARSHAL_CAPACITY;
    uint32_t at=0;
    for(int32_t i=0;i<n;i++) {
        uint32_t v=chars[i];if(v>=0xd800 && v<=0xdbff)v=0x10000+((v-0xd800)<<10)+(chars[++i]-0xdc00);
        if(v<128)data[at++]=(uint8_t)v;
        else if(v<2048){data[at++]=(uint8_t)(0xc0|(v>>6));data[at++]=(uint8_t)(0x80|(v&63));}
        else if(v<65536){data[at++]=(uint8_t)(0xe0|(v>>12));data[at++]=(uint8_t)(0x80|((v>>6)&63));data[at++]=(uint8_t)(0x80|(v&63));}
        else {data[at++]=(uint8_t)(0xf0|(v>>18));data[at++]=(uint8_t)(0x80|((v>>12)&63));data[at++]=(uint8_t)(0x80|((v>>6)&63));data[at++]=(uint8_t)(0x80|(v&63));}
    }
    out->data=data;out->length=(int32_t)bytes;return 0;
}
static int string_unpack(HaContext *c,HaMarshalFrame *f,const HaUtf8View *v,void *target) {
    HaUtf8View snapshot=*v;v=&snapshot;
    HaSequence *s=NULL;
    if(v->length==-1 && !v->data){copy(target,&s,sizeof(s));return 0;}
    if(v->length<0 || (v->length && !ha_marshal_contains(f,v->data,(uint32_t)v->length)))return HA_MARSHAL_ARGUMENT;
    uint32_t i=0,scalar,units=0;
    while(i<(uint32_t)v->length){if(!decode(v->data,(uint32_t)v->length,&i,&scalar))return HA_MARSHAL_ENCODING;units+=scalar>65535 ? 2 : 1;}
    s=ha_string_repeat(c,0,(int32_t)units);if(!s)return HA_MARSHAL_CAPACITY;
    uint16_t *chars=(uint16_t *)(s+1);i=0;uint32_t at=0;
    while(i<(uint32_t)v->length) {
        if(!decode(v->data,(uint32_t)v->length,&i,&scalar))return HA_MARSHAL_ENCODING;
        if((scalar>65535 ? 2u : 1u)>units-at)return HA_MARSHAL_ENCODING;
        if(scalar<=65535)chars[at++]=(uint16_t)scalar;
        else {scalar-=65536;chars[at++]=(uint16_t)(0xd800+(scalar>>10));chars[at++]=(uint16_t)(0xdc00+(scalar&1023));}
    }
    copy(target,&s,sizeof(s));return 0;
}
static int convert(HaContext *c,HaMarshalFrame *f,const HaMarshalType *t,const void *source,void *target,int unpack,unsigned depth) {
    if(!valid(t,depth) || !source || !target || !f || f->context!=c)return HA_MARSHAL_ARGUMENT;
    if(t->kind==HA_MARSHAL_STRING)return unpack ? string_unpack(c,f,source,target) : string_pack(c,f,source,target);
    if(t->kind==HA_MARSHAL_STRUCT) {
        if(!unpack)for(uint32_t i=0;i<t->native_bytes;i++)((uint8_t *)target)[i]=0;
        for(uint32_t i=0;i<t->field_count;i++) {
            const HaMarshalField *field=t->fields+i;
            int status=convert(c,f,field->type,(const uint8_t *)source+(unpack ? field->native_offset : field->managed_offset),
                (uint8_t *)target+(unpack ? field->managed_offset : field->native_offset),unpack,depth+1);
            if(status)return status;
        }
    } else if(t->kind>=HA_MARSHAL_U8) {
        uint32_t value=0;
        if(!unpack) {copy(&value,source,4);if(t->kind==HA_MARSHAL_BOOL)value=value!=0;copy(target,&value,t->native_bytes);}
        else {copy(&value,source,t->native_bytes);if(t->kind==HA_MARSHAL_I8)value=(uint32_t)(int32_t)(int8_t)value;
            if(t->kind==HA_MARSHAL_I16)value=(uint32_t)(int32_t)(int16_t)value;
            if(t->kind==HA_MARSHAL_BOOL)value=value!=0;
            copy(target,&value,4);}
    } else copy(target,source,t->native_bytes);
    return 0;
}
int32_t ha_marshal_pack(HaContext *c,HaMarshalFrame *f,const HaMarshalType *t,const void *m,void *n) {return convert(c,f,t,m,n,0,0);}
int32_t ha_marshal_unpack(HaContext *c,HaMarshalFrame *f,const HaMarshalType *t,const void *n,void *m) {return convert(c,f,t,n,m,1,0);}
static int overlap(const void *a,uint32_t an,const void *b,uint32_t bn) {
    uintptr_t x=(uintptr_t)a,y=(uintptr_t)b;if(!an || !bn)return 0;
    return x<=y ? y-x<an : x-y<bn;
}
int32_t ha_marshal_ref_disjoint(const HaMarshalType *a,const void *ap,const HaMarshalType *b,const void *bp) {
    return valid(a,0) && valid(b,0) && ap && bp && !overlap(ap,a->managed_bytes,bp,b->managed_bytes) ? 0 : HA_MARSHAL_ARGUMENT;
}
static int validate(const HaMarshalFrame *f,const HaMarshalType *t,const void *data,const void *forbidden,uint32_t bytes,unsigned depth) {
    if(!valid(t,depth) || !ha_marshal_contains(f,data,t->native_bytes) || (uintptr_t)data%t->native_alignment || overlap(data,t->native_bytes,forbidden,bytes))return HA_MARSHAL_ARGUMENT;
    if(t->kind==HA_MARSHAL_STRING) {
        const HaUtf8View *s=data;
        if(s->length==-1)return s->data ? HA_MARSHAL_ARGUMENT : 0;
        if(s->length<0 || (s->length && (!ha_marshal_contains(f,s->data,(uint32_t)s->length) || overlap(s->data,(uint32_t)s->length,forbidden,bytes))))return HA_MARSHAL_ARGUMENT;
    } else if(t->kind==HA_MARSHAL_STRUCT)for(uint32_t i=0;i<t->field_count;i++) {
        const HaMarshalField *field=t->fields+i;
        if(validate(f,field->type,(const uint8_t *)data+field->native_offset,forbidden,bytes,depth+1))return HA_MARSHAL_ARGUMENT;
    }
    return 0;
}
int32_t ha_marshal_validate(const HaMarshalFrame *f,const HaMarshalType *t,const void *data,const void *forbidden,uint32_t bytes) {return validate(f,t,data,forbidden,bytes,0);}
int32_t ha_marshal_export_storage(const HaMarshalFrame *f,const HaMarshalType *t,const void *data) {
    return valid(t,0) && ha_marshal_contains(f,data,t->native_bytes) && !((uintptr_t)data%t->native_alignment) ? 0 : HA_MARSHAL_ARGUMENT;
}
static int clone(HaMarshalFrame *f,const HaMarshalType *t,const void *source,void *target,unsigned depth) {
    if(!valid(t,depth) || !source || !target || !f || !f->data || f->used>f->capacity)return HA_MARSHAL_ARGUMENT;
    if(t->kind==HA_MARSHAL_STRING) {
        HaUtf8View view;copy(&view,source,sizeof(view));
        return ha_marshal_utf8(f,target,view.data,view.length);
    }
    if(t->kind==HA_MARSHAL_STRUCT) {
        for(uint32_t i=0;i<t->native_bytes;i++)((uint8_t *)target)[i]=0;
        for(uint32_t i=0;i<t->field_count;i++) {
            const HaMarshalField *field=t->fields+i;
            int status=clone(f,field->type,(const uint8_t *)source+field->native_offset,(uint8_t *)target+field->native_offset,depth+1);
            if(status)return status;
        }
        return 0;
    }
    copy(target,source,t->native_bytes);return 0;
}
int32_t ha_marshal_clone(HaMarshalFrame *f,const HaMarshalType *t,const void *source,void *target) {return clone(f,t,source,target,0);}
