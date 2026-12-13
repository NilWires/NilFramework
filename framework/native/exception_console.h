#ifndef NILFRAMEWORK_EXCEPTION_CONSOLE_H
#define NILFRAMEWORK_EXCEPTION_CONSOLE_H
#include "nilframework_runtime.h"
/* Bounded, allocation-free diagnostic output. Never treats message text as a format string. */
static inline void hex_exception_console_write(HaContext *context,void (*emit)(unsigned char)) {
    if(!context || !context->pending_exception || !emit)return;
    const HaException *exception=(const HaException *)context->pending_exception;
    const HaSequence *message=(const HaSequence *)exception->message;
    const uint16_t *text=message?(const uint16_t *)(message+1):exception->type_message;
    int32_t length=message?message->length:exception->type_message_length;
    if(!text || length<0){const char *fallback="<message unavailable>";while(*fallback)emit((unsigned char)*fallback++);return;}
    int32_t count=length>512?512:length;
    for(int32_t i=0;i<count;i++) {
        uint32_t value=text[i];
        if(value>=0xd800 && value<=0xdbff){
            if(i+1<count && text[i+1]>=0xdc00 && text[i+1]<=0xdfff){value=0x10000+((value-0xd800)<<10)+(text[++i]-0xdc00);}
            else value=0xfffd;
        }else if(value>=0xdc00 && value<=0xdfff)value=0xfffd;
        if(value=='\n' || value=='\r' || value==0){emit('\\');emit(value=='\n'?'n':value=='\r'?'r':'0');}
        else if(value<0x80)emit((unsigned char)value);
        else if(value<0x800){emit((unsigned char)(0xc0|(value>>6)));emit((unsigned char)(0x80|(value&63)));}
        else if(value<0x10000){emit((unsigned char)(0xe0|(value>>12)));emit((unsigned char)(0x80|((value>>6)&63)));emit((unsigned char)(0x80|(value&63)));}
        else{emit((unsigned char)(0xf0|(value>>18)));emit((unsigned char)(0x80|((value>>12)&63)));emit((unsigned char)(0x80|((value>>6)&63)));emit((unsigned char)(0x80|(value&63)));}
    }
    if(length>count){emit('.');emit('.');emit('.');}
}
#endif
