#include "nilframework_stacktrace.h"
extern HaContext hex_app_context;
void model_trace_collect(void){if(ha_collect(&hex_app_context)!=HA_OK)__builtin_trap();}
int32_t model_trace_records(void){return hex_trace_records(&hex_app_context);}
