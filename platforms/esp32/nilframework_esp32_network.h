#ifndef NILFRAMEWORK_ESP32_NETWORK_H
#define NILFRAMEWORK_ESP32_NETWORK_H
#ifdef __cplusplus
extern "C" {
#endif
/* Start the Wi-Fi station, the TCP/IP stack and the NilFramework network providers.
   Call once per boot, from a task, before the managed entry point. Returns 0, or a negative
   socket-style error; nothing is torn down on failure, so a second call is refused. */
int hex_esp32_network_start(void);
/* How far the start got: 0 not started, 12 everything installed. For diagnostics. */
int hex_esp32_network_stage(void);
/* TLS profile only. Install the entropy provider, the system clock service, the TLS client and
   the certificate decoder. Call once, after a successful hex_esp32_network_start, from the task
   that runs the managed entry point. Returns 0 or a negative error. The clock is not set. */
int hex_esp32_tls_start(void);
#ifdef __cplusplus
}
#endif
#endif
