#include "probe.h"
int run_gc(void) {
  for (int i = 0; i < 40; i++)
    if (!nilframework_smoke_step())
      return 1;
  return 0;
}
void abort(void) { __builtin_trap(); }
