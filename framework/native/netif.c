#include "nilframework_netif.h"
static HexNetifOps ops;
static int ready;
int hex_netif_init(uint32_t version, const HexNetifOps *value) {
  if (ready)
    return -10048;
  if (version != 1 || !value || !value->count || !value->read)
    return -10022;
  ops = *value;
  ready = 1;
  return 0;
}
int32_t hex_netif_count(void) {
  if (!ready)
    return -6;
  int n = ops.count();
  return n > 4 ? -10014 : n;
}
static void u32(uint8_t *p, uint32_t n) {
  for (int i = 0; i < 4; i++)
    p[i] = (uint8_t)(n >> (i * 8));
}
int32_t hex_netif_read(int32_t index, uint8_t *record) {
  if (!ready)
    return -6;
  if (index < 0 || !record)
    return -10022;
  int n = hex_netif_count();
  if (n < 0)
    return n;
  if (index >= n)
    return -10049;
  HexNetifInfo info = {0};
  int e = ops.read(index, &info);
  if (e < 0)
    return e;
  if ((info.type != 1 && info.type != 6 && info.type != 71 &&
       info.type != 72) ||
      (info.flags & ~7u) || info.dns_count < 0 || info.dns_count > 2)
    return -10014;
  for (int i = 0; i < 44; i++)
    record[i] = 0;
  u32(record, (uint32_t)info.type);
  u32(record + 4, info.flags);
  u32(record + 8, info.config_id);
  for (int i = 0; i < 6; i++)
    record[12 + i] = info.mac[i];
  for (int i = 0; i < 4; i++) {
    record[20 + i] = info.address[i];
    record[24 + i] = info.mask[i];
    record[28 + i] = info.gateway[i];
    record[32 + i] = info.dns[0][i];
    record[36 + i] = info.dns[1][i];
  }
  u32(record + 40, (uint32_t)info.dns_count);
  return 0;
}
int32_t hex_netif_configure(int32_t index, int32_t operation,
                            const uint8_t *data, int32_t count) {
  if (!ready)
    return -6;
  if (index < 0 || count < 0 || (count && !data))
    return -10022;
  int n = hex_netif_count();
  if (n < 0)
    return n;
  if (index >= n)
    return -10049;
  if ((operation >= 1 && operation <= 3 && count != 0) ||
      (operation == 4 && count != 12) ||
      (operation == 5 && count != 4 && count != 8) ||
      (operation == 6 && count != 6) || operation < 1 || operation > 6)
    return -10022;
  return ops.configure ? ops.configure(index, operation, data, count) : -6;
}
