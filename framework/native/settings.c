#include "nilframework_settings.h"
#include <limits.h>
#include <stddef.h>
#ifndef HEX_SETTINGS_KEYS
#define HEX_SETTINGS_KEYS 4
#endif
_Static_assert(HEX_SETTINGS_KEYS > 0 && HEX_SETTINGS_KEYS <= 8,
               "settings key budget is 1..8");
#define KEY_BYTES 31
#define VALUE_BYTES 256
#define PAGE 256
#define BANK 4096
#define MAGIC UINT32_C(0x31535448)
#define COMMIT UINT32_C(0xc01117ed)
enum {
  ARG = -2,
  BUSY = -3,
  HANDLE = -4,
  UNSUPPORTED = -6,
  IO = -8,
  LIMIT = -9,
  CORRUPT = -12,
  NOTFOUND = -13
};
typedef struct {
  uint16_t len;
  uint8_t key_len, used;
  uint8_t key[KEY_BYTES], value[VALUE_BYTES];
} Entry;
static HexSettingsOps ops;
static void *state;
static int initialized, token, serial, active = -1, poison;
static uint64_t sequence;
static Entry entries[HEX_SETTINGS_KEYS];
static uint32_t crc(const uint8_t *p, int n, uint32_t c) {
  for (int i = 0; i < n; i++) {
    c ^= p[i];
    for (int b = 0; b < 8; b++)
      c = (c >> 1) ^ (UINT32_C(0xedb88320) & (0u - (c & 1)));
  }
  return c;
}
static uint32_t u32(const uint8_t *p) {
  return (uint32_t)p[0] | (uint32_t)p[1] << 8 | (uint32_t)p[2] << 16 |
         (uint32_t)p[3] << 24;
}
static void put(uint8_t *p, uint32_t v) {
  for (int i = 0; i < 4; i++)
    p[i] = (uint8_t)(v >> (8 * i));
}
static void fill(uint8_t *p, int n, uint8_t b) {
  for (int i = 0; i < n; i++)
    p[i] = b;
}
static int same(const uint8_t *a, const uint8_t *b, int n) {
  for (int i = 0; i < n; i++)
    if (a[i] != b[i])
      return 0;
  return 1;
}
static int owned(void) {
  return !initialized ? UNSUPPORTED : ops.owner(state) == 1 ? 0 : BUSY;
}
static int valid(int t) {
  int e = owned();
  return e < 0 ? e : t <= 0 || t != token ? HANDLE : poison ? IO : 0;
}
int hex_settings_init(const HexSettingsConfig *c) {
  if (!c || c->version != 1 || !c->ops || !c->ops->owner || !c->ops->open ||
      !c->ops->close || !c->ops->read || !c->ops->erase || !c->ops->program)
    return ARG;
  if (c->ops->owner(c->state) != 1)
    return BUSY;
  if (token)
    return BUSY;
  ops = *c->ops;
  state = c->state;
  initialized = 1;
  return 0;
}
/* Reader validation does not update committed cache until a whole bank passes.
 */
static int load(int bank, Entry *out, uint64_t *seq) {
  uint8_t page[PAGE];
  if (ops.read(state, bank, 0, page, PAGE) < 0)
    return IO;
  int blank = 1;
  for (int i = 0; i < PAGE; i++)
    if (page[i] != 255)
      blank = 0;
  if (blank) {
    for (int o = PAGE; o < BANK; o += PAGE) {
      if (ops.read(state, bank, o, page, PAGE) < 0)
        return IO;
      for (int i = 0; i < PAGE; i++)
        if (page[i] != 255)
          return CORRUPT;
    }
    for (int i = 0; i < HEX_SETTINGS_KEYS; i++)
      out[i] = (Entry){0};
    *seq = 0;
    return 0;
  }
  if (u32(page) != MAGIC || u32(page + 4) != 1 || u32(page + 28) != COMMIT ||
      ~crc(page, 24, UINT32_MAX) != u32(page + 24))
    return CORRUPT;
  uint32_t length = u32(page + 16), expected = u32(page + 20);
  uint64_t ver = (uint64_t)u32(page + 8) | ((uint64_t)u32(page + 12) << 32);
  if (!ver || length > HEX_SETTINGS_KEYS * (KEY_BYTES + VALUE_BYTES + 3) ||
      length > BANK - PAGE)
    return CORRUPT;
  uint8_t bytes[HEX_SETTINGS_KEYS * (KEY_BYTES + VALUE_BYTES + 3)];
  if (length && ops.read(state, bank, PAGE, bytes, (int)length) < 0)
    return IO;
  if (~crc(bytes, (int)length, UINT32_MAX) != expected)
    return CORRUPT;
  for (int i = 0; i < HEX_SETTINGS_KEYS; i++)
    out[i] = (Entry){0};
  uint32_t at = 0;
  int index = 0;
  while (at < length) {
    if (length - at < 3 || index == HEX_SETTINGS_KEYS)
      return CORRUPT;
    int k = bytes[at++], n = bytes[at++];
    n |= (int)bytes[at++] << 8;
    if (k < 1 || k > KEY_BYTES || n > VALUE_BYTES ||
        length - at < (uint32_t)(k + n))
      return CORRUPT;
    Entry *e = &out[index];
    for (int i = 0; i < index; i++)
      if (out[i].key_len == k && same(out[i].key, bytes + at, k))
        return CORRUPT;
    e->used = 1;
    e->key_len = (uint8_t)k;
    e->len = (uint16_t)n;
    for (int j = 0; j < k; j++)
      e->key[j] = bytes[at++];
    for (int j = 0; j < n; j++)
      e->value[j] = bytes[at++];
    index++;
  }
  *seq = ver;
  return 0;
}
static int mount(void) {
  Entry other[HEX_SETTINGS_KEYS];
  uint64_t a = 0, b = 0;
  int x = load(0, entries, &a), y = load(1, other, &b);
  if (x == IO || y == IO)
    return IO;
  if (x < 0 && y < 0)
    return CORRUPT;
  /* Equal generations are only valid if they describe the same snapshot.
     Never silently pick one of two conflicting, CRC-valid histories. */
  if (x >= 0 && y >= 0 && a == b && a) {
    for (int i = 0; i < HEX_SETTINGS_KEYS; i++) {
      Entry *left=&entries[i], *right=&other[i];
      if (left->used!=right->used || left->key_len!=right->key_len ||
          left->len!=right->len || !same(left->key,right->key,left->key_len) ||
          !same(left->value,right->value,left->len))
        return CORRUPT;
    }
  }
  if (y >= 0 && (x < 0 || b > a)) {
    for (int i = 0; i < HEX_SETTINGS_KEYS; i++)
      entries[i] = other[i];
    sequence = b;
    active = b ? 1 : -1;
  } else {
    sequence = a;
    active = a ? 0 : -1;
  }
  poison = 0;
  return 0;
}
int32_t hex_settings_open(void) {
  int e = owned();
  if (e < 0)
    return e;
  if (token)
    return BUSY;
  if (serial == INT_MAX)
    return LIMIT;
  e = ops.open(state);
  if (e < 0)
    return e;
  e = mount();
  if (e < 0) {
    ops.close(state);
    return e;
  }
  token = ++serial;
  return token;
}
int32_t hex_settings_close(int32_t t) {
  int e = owned();
  if (e < 0)
    return e;
  if (t <= 0 || t != token)
    return HANDLE;
  ops.close(state);
  token = poison = 0;
  for (int i = 0; i < HEX_SETTINGS_KEYS; i++)
    entries[i] = (Entry){0};
  return 0;
}
static int find(const uint8_t *k, int n) {
  for (int i = 0; i < HEX_SETTINGS_KEYS; i++)
    if (entries[i].used && entries[i].key_len == n &&
        same(entries[i].key, k, n))
      return i;
  return -1;
}
static int key(const uint8_t *k, int n) {
  return !k || n < 1 || n > KEY_BYTES ? ARG : 0;
}
int32_t hex_settings_length(int32_t t, const uint8_t *k, int32_t n) {
  int e = valid(t);
  if (e < 0)
    return e;
  if (key(k, n) < 0)
    return ARG;
  int i = find(k, n);
  return i < 0 ? NOTFOUND : entries[i].len;
}
int32_t hex_settings_read(int32_t t, const uint8_t *k, int32_t n, uint8_t *v,
                          int32_t cap) {
  int e = hex_settings_length(t, k, n);
  if (e < 0)
    return e;
  if (cap < e || (!v && e))
    return ARG;
  int i = find(k, n);
  for (int j = 0; j < e; j++)
    v[j] = entries[i].value[j];
  return e;
}
static int save(const Entry *next) {
  if (sequence == UINT64_MAX)
    return LIMIT;
  uint8_t body[HEX_SETTINGS_KEYS * (KEY_BYTES + VALUE_BYTES + 3)], page[PAGE];
  int n = 0;
  for (int i = 0; i < HEX_SETTINGS_KEYS; i++)
    if (next[i].used) {
      const Entry *e = &next[i];
      body[n++] = e->key_len;
      body[n++] = (uint8_t)e->len;
      body[n++] = (uint8_t)(e->len >> 8);
      for (int j = 0; j < e->key_len; j++)
        body[n++] = e->key[j];
      for (int j = 0; j < e->len; j++)
        body[n++] = e->value[j];
    }
  int bank = active == 0 ? 1 : 0, e = ops.erase(state, bank);
  if (e < 0)
    goto failed;
  for (int at = 0; at < n; at += PAGE) {
    fill(page, PAGE, 255);
    int count = n - at;
    if (count > PAGE)
      count = PAGE;
    for (int j = 0; j < count; j++)
      page[j] = body[at + j];
    if (ops.program(state, bank, PAGE + at, page, PAGE) < 0)
      goto failed;
  }
  uint32_t digest = UINT32_MAX;
  for (int at = 0; at < n; at += PAGE) {
    int count = n - at;
    if (count > PAGE)
      count = PAGE;
    if (ops.read(state, bank, PAGE + at, page, count) < 0)
      goto failed;
    digest = crc(page, count, digest);
  }
  if (digest != crc(body, n, UINT32_MAX))
    goto failed;
  fill(page, PAGE, 255);
  put(page, MAGIC);
  put(page + 4, 1);
  uint64_t ver = sequence + 1;
  put(page + 8, (uint32_t)ver);
  put(page + 12, (uint32_t)(ver >> 32));
  put(page + 16, (uint32_t)n);
  put(page + 20, ~digest);
  put(page + 24, ~crc(page, 24, UINT32_MAX));
  put(page + 28, COMMIT);
  if (ops.program(state, bank, 0, page, PAGE) < 0)
    goto failed;
  /* Read back metadata + payload too: a successful SDK return is not evidence.
   */
  {
    Entry verified[HEX_SETTINGS_KEYS];
    uint64_t read_seq;
    if (load(bank, verified, &read_seq) < 0 || read_seq != ver)
      goto failed;
    for (int i = 0; i < HEX_SETTINGS_KEYS; i++)
      entries[i] = verified[i];
    active = bank;
    sequence = ver;
    return 0;
  }
failed:
  if (mount() < 0)
    poison = 1;
  return IO;
}
int32_t hex_settings_write(int32_t t, const uint8_t *k, int32_t n,
                           const uint8_t *v, int32_t length) {
  int e = valid(t);
  if (e < 0)
    return e;
  if (key(k, n) < 0 || length < 0 || length > VALUE_BYTES || (!v && length))
    return ARG;
  int i = find(k, n);
  if (i >= 0 && entries[i].len == length && same(entries[i].value, v, length))
    return 0;
  Entry next[HEX_SETTINGS_KEYS];
  for (int j = 0; j < HEX_SETTINGS_KEYS; j++)
    next[j] = entries[j];
  if (i < 0) {
    for (int j = 0; j < HEX_SETTINGS_KEYS; j++)
      if (!next[j].used) {
        i = j;
        break;
      }
    if (i < 0)
      return LIMIT;
  }
  next[i] = (Entry){.len = (uint16_t)length, .key_len = (uint8_t)n, .used = 1};
  for (int j = 0; j < n; j++)
    next[i].key[j] = k[j];
  for (int j = 0; j < length; j++)
    next[i].value[j] = v[j];
  return save(next);
}
int32_t hex_settings_delete(int32_t t, const uint8_t *k, int32_t n) {
  int e = valid(t);
  if (e < 0)
    return e;
  if (key(k, n) < 0)
    return ARG;
  int i = find(k, n);
  if (i < 0)
    return 0;
  Entry next[HEX_SETTINGS_KEYS];
  for (int j = 0; j < HEX_SETTINGS_KEYS; j++)
    next[j] = entries[j];
  next[i] = (Entry){0};
  e = save(next);
  return e < 0 ? e : 1;
}
