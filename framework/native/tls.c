#include "nilframework_socket_tls.h"
#include "nilframework_tls.h"
#include <limits.h>
enum {
  ARG = -2,
  BUSY = -3,
  HANDLE = -4,
  NS = -6,
  IO = -8,
  LIMIT = -9,
  CLEANUP = -11
};
typedef struct {
  int token, socket, lease, closing, closed, quarantine, poison, pending;
  uintptr_t handle;
} Slot;
static Slot slots[2];
static HexTlsOps ops;
static int ready, serial;
static Slot *find(int token) {
  for (int i = 0; i < 2; i++)
    if (token > 0 && slots[i].token == token)
      return &slots[i];
  return 0;
}
static Slot *live(int token) {
  Slot *s = find(token);
  return s && !s->closing && !s->quarantine && !s->poison ? s : 0;
}
static int close_slot(Slot *s) {
  s->closing = 1;
  if (!s->closed && s->handle) {
    int r = ops.close(s->handle);
    if (r != 0)
      return r < 0 ? r : IO;
  }
  s->closed = 1;
  int r = hex_socket_tls_release(s->lease);
  if (r != 0)
    return r < 0 ? r : IO;
  *s = (Slot){0};
  return 0;
}
int hex_tls_init(uint32_t version, const HexTlsOps *value) {
  if (ready)
    return BUSY;
  if ((version != 1 && version != 2) || !value || value->capacity < 0 || value->capacity > 2 ||
      !value->open || !value->close || !value->read || !value->write ||
      !value->available)
    return ARG;
  ops = *value;
  if (version == 1)
    ops.handshake = 0;
  ready = 1;
  return 0;
}
static int blob(const void *p, int n) {
  return n >= 0 && n <= 16384 && (!n || p);
}
static int32_t open_slot(int32_t socket, int32_t server, int32_t protocol,
                         int32_t verification, const uint8_t *host,
                         int32_t host_length, const uint8_t *certificate,
                         int32_t certificate_length, const uint8_t *key,
                         int32_t key_length, const uint8_t *anchor,
                         int32_t anchor_length, int32_t timeout,
                         int deferred) {
  if ((unsigned)server > 1 || host_length < 0 || host_length > 253 ||
      (!host && host_length) || (!server && !host_length) ||
      !blob(certificate, certificate_length) || !blob(key, key_length) ||
      !blob(anchor, anchor_length) || timeout < 1 ||
      (verification != 1 && verification != 2 && verification != 4 &&
       verification != 8))
    return ARG;
  for (int i = 0; i < host_length; i++)
    if (host[i] < 33 || host[i] > 126)
      return ARG;
  if (protocol != 3072)
    return NS;
  if (!ready || !ops.capacity)
    return NS;
  for (int i = 0; i < 2; i++)
    if (slots[i].quarantine && close_slot(&slots[i]) < 0)
      return CLEANUP;
  if (serial == INT_MAX)
    return LIMIT;
  Slot *s = 0;
  int used = 0;
  for (int i = 0; i < 2; i++)
    if (slots[i].token)
      used++;
    else if (!s)
      s = &slots[i];
  if (!s || used >= ops.capacity)
    return LIMIT;
  int lease = hex_socket_tls_acquire(socket);
  if (lease < 0)
    return lease;
  *s = (Slot){.token = ++serial, .socket = socket, .lease = lease};
  HexTlsConfig config = {
      server,      protocol,           verification, timeout,
      host,        certificate,        key,          anchor,
      host_length, certificate_length, key_length,   anchor_length,
      deferred && ops.handshake};
  s->pending = config.deferred;
  int r = ops.open(&config, lease, &s->handle);
  if (r > 0 || (!r && !s->handle))
    r = IO;
  if (r < 0) {
    s->quarantine = 1;
    if (close_slot(s) < 0)
      return CLEANUP;
    return r;
  }
  return s->token;
}
int32_t hex_tls_open(int32_t socket, int32_t server, int32_t protocol,
                     int32_t verification, const uint8_t *host,
                     int32_t host_length, const uint8_t *certificate,
                     int32_t certificate_length, const uint8_t *key,
                     int32_t key_length, const uint8_t *anchor,
                     int32_t anchor_length, int32_t timeout) {
  return open_slot(socket, server, protocol, verification, host, host_length,
                   certificate, certificate_length, key, key_length, anchor,
                   anchor_length, timeout, 0);
}
int32_t hex_tls_open_begin(int32_t socket, int32_t server, int32_t protocol,
                           int32_t verification, const uint8_t *host,
                           int32_t host_length, const uint8_t *certificate,
                           int32_t certificate_length, const uint8_t *key,
                           int32_t key_length, const uint8_t *anchor,
                           int32_t anchor_length, int32_t timeout) {
  return open_slot(socket, server, protocol, verification, host, host_length,
                   certificate, certificate_length, key, key_length, anchor,
                   anchor_length, timeout, 1);
}
int32_t hex_tls_handshake(int32_t token, int32_t wait_ms) {
  if (wait_ms < 0)
    return ARG;
  Slot *s = live(token);
  if (!s)
    return HANDLE;
  if (!s->pending)
    return 0;
  int r = ops.handshake(s->handle, wait_ms);
  if (r == 1 || r == 2)
    return r;
  if (r == 0) {
    s->pending = 0;
    return 0;
  }
  if (r > 0)
    r = IO;
  s->quarantine = 1;
  if (close_slot(s) < 0)
    return CLEANUP;
  return r;
}
int32_t hex_tls_close(int32_t token) {
  Slot *s = find(token);
  return s ? close_slot(s) : HANDLE;
}
int32_t hex_tls_recover_socket(int32_t socket) {
  if (socket < 1)
    return ARG;
  for (int i = 0; i < 2; i++)
    if (slots[i].token && slots[i].socket == socket && slots[i].quarantine) {
      int r = close_slot(&slots[i]);
      if (r < 0)
        return r;
    }
  return 0;
}
static int range(const void *p, int capacity, int offset, int count,
                 int timeout) {
  return capacity >= 0 && offset >= 0 && offset <= capacity && count >= 0 &&
         count <= capacity - offset && (!capacity || p) && timeout > 0;
}
int32_t hex_tls_read(int32_t token, uint8_t *data, int32_t capacity,
                     int32_t offset, int32_t count, int32_t timeout) {
  if (!range(data, capacity, offset, count, timeout))
    return ARG;
  Slot *s = live(token);
  if (!s)
    return HANDLE;
  if (s->pending)
    return BUSY;
  if (!count)
    return 0;
  int n = 0, r = ops.read(s->handle, data + offset, count, timeout, &n);
  if (r != 0 || n < 0 || n > count) {
    s->poison = 1;
    return r < 0 ? r : IO;
  }
  return n;
}
int32_t hex_tls_write(int32_t token, const uint8_t *data, int32_t capacity,
                      int32_t offset, int32_t count, int32_t timeout) {
  if (!range(data, capacity, offset, count, timeout))
    return ARG;
  Slot *s = live(token);
  if (!s)
    return HANDLE;
  if (s->pending)
    return BUSY;
  if (!count)
    return 0;
  int n = 0, r = ops.write(s->handle, data + offset, count, timeout, &n);
  if (r != 0 || n < 1 || n > count) {
    s->poison = 1;
    return r < 0 ? r : IO;
  }
  return n;
}
int32_t hex_tls_available(int32_t token) {
  Slot *s = live(token);
  if (!s)
    return HANDLE;
  if (s->pending)
    return BUSY;
  int r = ops.available(s->handle);
  if (r < 0)
    s->poison = 1;
  return r;
}
