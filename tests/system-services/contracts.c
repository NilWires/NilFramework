#include "nilframework_system.h"
int system_contracts(void) {
  int y, m, d, h, min, s;
  for (int year = 1; year <= 400; year++) {
    for (int month = 1; month <= 12; month++) {
      int64_t t = hex_system_ticks(year, month, 1, 23, 59, 58);
      if (t < 0 || hex_system_date(t, &y, &m, &d, &h, &min, &s) || y != year ||
          m != month || d != 1 || h != 23 || min != 59 || s != 58)
        return 1;
    }
  }
  if (hex_system_ticks(1900, 2, 29, 0, 0, 0) != -1 ||
      hex_system_ticks(2000, 2, 29, 0, 0, 0) < 0 ||
      hex_system_date(INT64_C(3155378975999999999), &y, &m, &d, &h, &min, &s) ||
      y != 9999 || m != 12 || d != 31)
    return 2;
  return 0;
}
