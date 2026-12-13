#include "nilframework_dns.h"
static HexDnsOps ops;
static HexDnsAsyncOps async_ops;
static int ready, async_ready;
int hex_dns_init(uint32_t version, const HexDnsOps *value) {
  if (version != 1 || !value || !value->lookup)
    return -10022;
  ops = *value;
  ready = 1;
  return 0;
}
int hex_dns_async_init(uint32_t version, const HexDnsAsyncOps *value) {
  if (version != 1 || !value || !value->begin || !value->poll)
    return -10022;
  async_ops = *value;
  async_ready = 1;
  return 0;
}
static int host_name(const uint8_t *host, int32_t count, char *name) {
  if (!host || count < 1 || count > 253)
    return 0;
  for (int i = 0; i < count; i++) {
    if (host[i] == 0)
      return 0;
    name[i] = (char)host[i];
  }
  name[count] = 0;
  return 1;
}
/* Checks what a provider returned and writes the records. */
static int32_t records(const HexResolvedAddress *result, int n, uint8_t *output,
                       int32_t capacity) {
  if (n < 0)
    return n;
  if (n == 0)
    return -11001;
  if (n > capacity)
    return -10014;
  for (int i = 0; i < n; i++)
    if ((result[i].family != 2 && result[i].family != 23) ||
        (result[i].family == 2 && result[i].scope != 0))
      return -10014;
  for (int i = 0; i < n; i++) {
    uint8_t *p = output + i * 24;
    for (int j = 0; j < 4; j++) {
      p[j] = (uint8_t)((uint32_t)result[i].family >> (j * 8));
      p[4 + j] = (uint8_t)(result[i].scope >> (j * 8));
    }
    for (int j = 0; j < 16; j++)
      p[8 + j] = result[i].address[j];
  }
  return n;
}
int32_t hex_dns_resolve(const uint8_t *host, int32_t count, uint8_t *output,
                        int32_t capacity) {
  char name[254];
  if (!output || capacity < 1 || capacity > 8 || !host_name(host, count, name))
    return -10022;
  if (!ready)
    return -6;
  HexResolvedAddress result[8] = {{0}};
  return records(result, ops.lookup(name, result, capacity), output, capacity);
}
int32_t hex_dns_resolve_begin(const uint8_t *host, int32_t count) {
  char name[254];
  if (!host_name(host, count, name))
    return -10022;
  if (!ready || !async_ready)
    return -6;
  return async_ops.begin(name);
}
int32_t hex_dns_resolve_poll(uint8_t *output, int32_t capacity,
                             int32_t wait_ms) {
  if (!output || capacity < 1 || capacity > 8 || wait_ms < 0)
    return -10022;
  if (!ready || !async_ready)
    return -6;
  HexResolvedAddress result[8] = {{0}};
  int n = async_ops.poll(result, capacity, wait_ms);
  return n == -10035 ? n : records(result, n, output, capacity);
}
