/* The serial console of an ESP32 board for the managed Console and Debug classes.
 * Kept apart from the device drivers: it needs the C library's stdio, which the host
 * builds of those drivers do not have. */
#include "freertos/FreeRTOS.h"
#include <stdint.h>
#include <stdio.h>

/* Returns the number of bytes written, or a negative value when called where it must not be. */
int32_t hex_console_write(const uint8_t *text, int32_t count) {
  if (!text || count < 0 || xPortInIsrContext()) return -22;
  size_t written = fwrite(text, 1, (size_t)count, stdout);
  fflush(stdout);
  return (int32_t)written;
}
