#ifndef NILFRAMEWORK_ESP32_WIFI_H
#define NILFRAMEWORK_ESP32_WIFI_H
#include "esp_netif.h"
#ifdef __cplusplus
extern "C" {
#endif
/* BSP first initializes/starts Wi-Fi STA/APSTA, registers its netif, selects
   Wi-Fi credential storage and installs its native reconnection policy.
   set_reconnection(0) is called at the start of every connect and disconnect.
   dispatch must queue exactly one deferred native job on success; on failure
   it must not invoke/retain the job. Worker stack >= 4096 bytes. It must never
   invoke managed code. No other application may run SDK scans concurrently.
   All supplied callbacks/netif handles have boot lifetime. */
typedef struct {
 esp_netif_t *station;int interface_index;
 unsigned connect_timeout_ms,cancel_timeout_ms;
 esp_err_t (*set_reconnection)(int automatic);
 esp_err_t (*dispatch)(void (*job)(void *),void *argument);
 /* Optional. What the BSP's event handler knows about the link since the last
    set_reconnection(0): 1 associated, 0 still trying, or minus the connection
    status of a failure (-1 invalid credential, -2 network not available,
    -5 unspecified, -6 unsupported authentication). Without it the adapter polls
    the driver, which cannot tell a wrong password from a slow access point. */
 int (*link_state)(void);
} HexEspWifiConfig;
int hex_esp32_wifi_init(const HexEspWifiConfig *);
#ifdef __cplusplus
}
#endif
#endif
