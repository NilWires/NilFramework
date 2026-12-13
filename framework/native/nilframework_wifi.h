#ifndef NILFRAMEWORK_WIFI_H
#define NILFRAMEWORK_WIFI_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
/* Optional serialized BSP radio service, stable indices for one boot.
   Synchronous connect is bounded by the provider and returns NF status 0..6.
   No callback invokes managed code; scan completion is polled by Scheduler.
   No operation may retain supplied pointers. disconnect is idempotent and
   leaves the BSP-owned driver/interface running. cancel must release pending scan
   state idempotently (including after scan_read); scan_read consumes all provider
   result storage on success. A failed cancel is quarantined and retried before the next scan. */
typedef struct {uint8_t bssid[6],ssid[32],ssid_length;int8_t rssi;} HexWifiNetwork;
typedef struct {
 int (*count)(void);int (*interface_index)(int adapter);
 int (*connect)(int adapter,const uint8_t *ssid,int ssid_length,const uint8_t *password,int password_length,int reconnection);
 int (*disconnect)(int adapter);
 int (*scan_start)(int adapter);int (*scan_poll)(int adapter);
 int (*scan_read)(int adapter,HexWifiNetwork *records,int capacity);
 int (*scan_cancel)(int adapter);
 int (*device_name)(int adapter,const uint8_t *name,int length);
} HexWifiOps;
int hex_wifi_init(uint32_t version,const HexWifiOps *);
int32_t hex_wifi_count(void);
int32_t hex_wifi_interface(int32_t adapter);
int32_t hex_wifi_connect(int32_t adapter,const uint8_t *ssid,int32_t ssid_length,const uint8_t *password,int32_t password_length,int32_t reconnection);
int32_t hex_wifi_disconnect(int32_t adapter);
int32_t hex_wifi_name(int32_t adapter,const uint8_t *name,int32_t length);
int32_t hex_wifi_scan_start(int32_t adapter);
int32_t hex_wifi_scan_poll(int32_t ticket);
/* Up to 16 fixed 40-byte records: MAC6, SSID length, signed RSSI, SSID32. */
int32_t hex_wifi_scan_read(int32_t ticket,uint8_t *records,int32_t capacity);
int32_t hex_wifi_scan_cancel(int32_t ticket);
/* Additive optional extension; install once after hex_wifi_init. A connect that
   does not wait: begin starts the request and returns 0, poll returns 0 while
   it is in progress and 1 + NF status (1..7) once it ended; both return a
   negative error otherwise. The request stays bounded by the provider. Without
   this extension a connect waits inside the provider and managed callbacks do
   not run meanwhile. */
typedef struct {
 int (*begin)(int adapter,const uint8_t *ssid,int ssid_length,const uint8_t *password,int password_length,int reconnection);
 int (*poll)(int adapter);
} HexWifiConnectOps;
int hex_wifi_connect_init(uint32_t version,const HexWifiConnectOps *);
int32_t hex_wifi_connect_begin(int32_t adapter,const uint8_t *ssid,int32_t ssid_length,const uint8_t *password,int32_t password_length,int32_t reconnection);
int32_t hex_wifi_connect_poll(int32_t adapter);
#ifdef __cplusplus
}
#endif
#endif
