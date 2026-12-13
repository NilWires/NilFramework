#ifndef NILFRAMEWORK_ESP32_NETIF_H
#define NILFRAMEWORK_ESP32_NETIF_H
#include "esp_netif.h"
#include "nilframework_netif.h"
#ifdef __cplusplus
extern "C" {
#endif
/* BSP owns handles for the entire boot. Call once after esp_netif setup.
   auto_dns describes BSP policy, not an inference from interface names. */
typedef struct {esp_netif_t *handle;int32_t type;uint32_t config_id;int auto_dns;} HexEspNetif;
int hex_esp32_netif_init(const HexEspNetif *interfaces,int count);
#ifdef __cplusplus
}
#endif
#endif
