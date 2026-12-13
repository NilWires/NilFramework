#include "probe.h"
#include <zephyr/kernel.h>
#include <zephyr/sys/printk.h>
extern int nilframework_nrf_board_init(void);
int main(void) {
  int status = nilframework_nrf_board_init();
  printk("NilFramework nRF54L15 ABI=5 init=%d radio=off\n", status);
  if (status)
    return status;
  for (unsigned i = 0;; i++) {
    int pass = nilframework_smoke_step();
    printk("C#/GC %s round=%u stress=%u live=%u reclaimed=%u\n",
           pass ? "PASS" : "FAIL", i, nilframework_smoke_report.stress,
           nilframework_smoke_report.live_objects, nilframework_smoke_report.reclaimed);
    if (!pass)
      return -1;
    k_msleep(1000);
  }
}
