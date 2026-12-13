#define TLS_MODEL_SDK 1
#ifndef TLS_MODEL_REQUEST
#define TLS_MODEL_REQUEST "GET / HTTP/1.0\r\n\r\n"
#endif
#ifndef TLS_MODEL_RESPONSE
#define TLS_MODEL_RESPONSE "HTTP/1.0 200 OK\r\nContent-Length: 2\r\n\r\nOK"
#endif
#include "../tls/managed_model.c"
#include "nilframework_dns.h"
#include "nilframework_netif.h"
#ifdef SSL_SAMPLE_WIFI_MODEL
#include "nilframework_wifi.h"
#endif
static int sample_errors;
static int interfaces(void) { return 1; }
static int read_info(int index, HexNetifInfo *info) {
  if (index)
    sample_errors++;
  *info = (HexNetifInfo){.type =
#ifdef SSL_SAMPLE_WIFI_MODEL
                             71,
#else
                             6,
#endif
                         .flags = 7,
                         .address = {192, 0, 2, 10}};
  return 0;
}
static int lookup(const char *host, HexResolvedAddress *out, int capacity) {
  if (strcmp(host, "global-root-ca.chain-demos.digicert.com") || capacity < 1) {
    sample_errors++;
    return -11001;
  }
  out[0] = (HexResolvedAddress){.family = 2, .address = {192, 0, 2, 20}};
  return 1;
}
#ifdef SSL_SAMPLE_WIFI_MODEL
static int wifi_count(void) { return 1; }
static int wifi_index(int index) {
  if (index)
    sample_errors++;
  return 0;
}
static int wifi_connect(int i, const uint8_t *s, int sn, const uint8_t *p,
                        int pn, int r) {
  (void)i;
  (void)s;
  (void)sn;
  (void)p;
  (void)pn;
  (void)r;
  sample_errors++;
  return -6;
}
static int wifi_simple(int i) {
  (void)i;
  sample_errors++;
  return -6;
}
static int wifi_read(int i, HexWifiNetwork *r, int n) {
  (void)i;
  (void)r;
  (void)n;
  sample_errors++;
  return -6;
}
#endif
int32_t hex_thread_sleep_ms(int32_t ms) {
  if (ms < 0)
    return -1;
  monotonic += (int64_t)ms * 10000;
  return 0;
}
int32_t hex_gpio_irq_poll_timed(int32_t *p, int32_t *e, int32_t *g,
                                int64_t *t) {
  (void)p;
  (void)e;
  (void)g;
  (void)t;
  return 0;
}
int32_t hex_gpio_irq_dropped(void) { return 0; }
int32_t hex_gpio_count(void) { return 48; }
int32_t hex_gpio_close(int32_t pin) {
  (void)pin;
  return -1;
}
void abort(void) { __builtin_trap(); }
static HaContext sample_context;
uint16_t task_test_error[128];
alignas(max_align_t) static uint8_t sample_arena[262144];
extern int32_t ha_entry(HaContext *);
int run_ssl_sample(void) {
  static int ready;
  if (!ready) {
    HexNetifOps netif = {interfaces, read_info, 0};
    HexDnsOps dns = {lookup};
    if (hex_netif_init(1, &netif) || hex_dns_init(1, &dns))
      return 1;
#ifdef SSL_SAMPLE_WIFI_MODEL
    HexWifiOps wifi = {wifi_count,  wifi_index,  wifi_connect,
                       wifi_simple, wifi_simple, wifi_simple,
                       wifi_read,   wifi_simple, 0};
    if (hex_wifi_init(1, &wifi))
      return 8;
#endif
    ready = 1;
  }
  if (ha_context_init(&sample_context, sample_arena, sizeof(sample_arena)) !=
      HA_OK)
    return 2;
  sample_context.stress_gc = 1;
  for (int i = 0; i < 3; i++) {
    if (tls_model_reset(
#ifdef SSL_SAMPLE_REJECT_CERT
            2
#else
            0
#endif
            ))
      return 3;
    sample_errors = 0;
    int result = ha_entry(&sample_context);
    if (sample_context.pending_exception) {
      HaObject *error=sample_context.pending_exception;
      HaSequence *message=(HaSequence*)ha_exception_message(&sample_context,error);
      if(message){const uint16_t *text=(const uint16_t*)(message+1);for(int i=0;i<message->length && i<127;i++)task_test_error[i]=text[i];}
      return 10000+ha_exception_kind(&sample_context);
    }
    if (result != 255)
      return result + 1000;
    if (sample_errors || tls_model_status())
      return 4;
#ifdef SSL_SAMPLE_REJECT_CERT
    if (requests || replies)
      return 9;
#else
    if (requests != 1 || replies != 1)
      return 9;
#endif
    if (sample_context.roots || sample_context.value_roots ||
        sample_context.eh_frames)
      return 5;
    if (ha_collect(&sample_context) != HA_OK || sample_context.handles)
      return 6;
  }
  sample_context.statics = NULL;
  HaHeapStats stats;
  return ha_collect(&sample_context) == HA_OK &&
                 ha_heap_stats(&sample_context, &stats) == HA_OK &&
                 stats.objects == stats.literal_objects
             ? 0
             : 7;
}
