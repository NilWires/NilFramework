#include "sdk.h"
#define sdk_gpio0 sdk_gpio[0]
#define sdk_gpio1 sdk_gpio[1]
#define sdk_gpio2 sdk_gpio[2]
#define sdk_spi22 sdk_spi
#define sdk_i2c21 sdk_i2c
#define sdk_uart30 sdk_uart
#define sdk_pwm20 sdk_pwm
#define DT_NODELABEL(n) sdk_##n
#define DEVICE_DT_GET(n) (&n)
