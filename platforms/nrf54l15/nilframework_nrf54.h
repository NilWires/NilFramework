#ifndef NILFRAMEWORK_NRF54_H
#define NILFRAMEWORK_NRF54_H
#include "nilframework_port.h"
#include <zephyr/device.h>
/* Board bindings mirror devicetree. No pin routing is inferred at runtime.
   All serial personalities sharing an IP block must use the same hardware ID.
 */
typedef struct {
  const struct device *device;
  int hardware_id;
  const struct pinctrl_dev_config *pins;
} HnDevice;
typedef struct {
  HnDevice ip;
  int sck, mosi, miso;
  uint32_t max_hz;
} HnSpi;
typedef struct {
  HnDevice ip;
  int sda, scl;
} HnI2c;
typedef struct {
  HnDevice ip;
  int tx, rx;
} HnUart;
typedef struct {
  HnDevice ip;
  int pin, channel;
} HnPwm;
int hn_claim(const HnDevice *binding);
void hn_release(const HnDevice *binding);
int hn_error(int error);
const struct device *hn_gpio(const HxPortConfig *, int pin);
#endif
