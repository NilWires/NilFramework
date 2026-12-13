#include "nilframework_runtime.h"
#include "expected.h"
#include <stdalign.h>
static HaContext context;alignas(max_align_t)static uint8_t arena[8192];
extern uint32_t ha_entry(HaContext *);
void abort(void){__builtin_trap();}
int run_char_case(void){
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1;
 uint32_t result=ha_entry(&context);
 return result==EXPECTED_DIGEST && !context.pending_exception && !context.roots && !context.value_roots?0:2;
}
