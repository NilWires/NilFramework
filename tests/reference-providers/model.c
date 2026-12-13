#include "nilframework_runtime.h"
#include <stdalign.h>
static HaContext context;alignas(max_align_t)static unsigned char arena[16384];
extern int32_t ha_entry(HaContext *);
void abort(void){__builtin_trap();}
int run_provider(void){if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1;int n=ha_entry(&context);return n==37 && !context.pending_exception && !context.roots && !context.value_roots && !context.handles?0:2;}
