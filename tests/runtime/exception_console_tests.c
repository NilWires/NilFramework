#include "exception_console.h"
#include <stdalign.h>
static unsigned char output[4096];static int used;
static void emit(unsigned char value){if(used<4096)output[used++]=value;}
static int equal(const unsigned char *expected,int n){if(used!=n)return 0;for(int i=0;i<n;i++)if(output[i]!=expected[i])return 0;return 1;}
#define CHECK(x) do{if(!(x))return __LINE__;}while(0)
int run_exception_console(void){
    static alignas(max_align_t) unsigned char arena[16384];HaContext context;
    CHECK(ha_context_init(&context,arena,sizeof(arena))==HA_OK);context.stress_gc=1;
    used=0;hex_exception_console_write(&context,emit);CHECK(used==0);
    static const uint16_t text[]={'s','e','n','s','o','r',' ','%','s','\n',0x0416,0xd83d,0xde00};
    HaSequence *message=ha_string_literal(&context,text,13);CHECK(message);
    HaObject *error=ha_exception_new(&context,HA_EX_INVALID_OPERATION,(HaObject*)message,0);CHECK(error);
    ha_exception_throw(&context,error);size_t before=context.allocations;HaStatus status=context.status;
    used=0;hex_exception_console_write(&context,emit);
    static const unsigned char expected[]="sensor %s\\n\xd0\x96\xf0\x9f\x98\x80";
    CHECK(equal(expected,sizeof(expected)-1));CHECK(context.pending_exception==error && context.status==status && context.allocations==before);
    ha_exception_clear(&context);
    static const uint16_t malformed[]={0xd800,0,'\r'};
    message=ha_string_literal(&context,malformed,3);CHECK(message);
    error=ha_exception_new(&context,HA_EX_APPLICATION,(HaObject*)message,0);CHECK(error);ha_exception_throw(&context,error);
    used=0;hex_exception_console_write(&context,emit);
    static const unsigned char escaped[]="\xef\xbf\xbd\\0\\r";CHECK(equal(escaped,sizeof(escaped)-1));
    ha_exception_clear(&context);ha_exception_raise(&context,HA_EX_NULL_REFERENCE);
    CHECK(ha_exception_message(&context,context.pending_exception));before=context.allocations;used=0;hex_exception_console_write(&context,emit);
    CHECK(used>0 && output[0]!='<' && context.allocations==before);
    ha_exception_clear(&context);message=ha_string_repeat(&context,'x',600);CHECK(message);
    error=ha_exception_new(&context,HA_EX_APPLICATION,(HaObject*)message,0);CHECK(error);ha_exception_throw(&context,error);
    used=0;before=context.allocations;hex_exception_console_write(&context,emit);CHECK(used==515 && output[511]=='x' && output[514]=='.' && context.allocations==before);
    ha_exception_clear(&context);ha_exception_raise(&context,HA_EX_OOM);before=context.allocations;used=0;hex_exception_console_write(&context,emit);CHECK(used>0 && context.allocations==before);
    return 0;
}
