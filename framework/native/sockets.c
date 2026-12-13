#include "nilframework_socket_options.h"
#include "nilframework_socket_connect.h"
#include "nilframework_socket_multicast.h"
#include "nilframework_socket_poll.h"
#include "nilframework_socket_server.h"
#include "nilframework_socket_tls.h"
#include "nilframework_sockets.h"
#include <limits.h>
enum {
  ARG = -10022,
  HANDLE = -10038,
  LIMIT = -10024,
  IO = -10014,
  UNSUPPORTED = -6
};
typedef struct {
  int token, family, type, quarantine, secure, connected;
  uintptr_t native;
} Slot;
static Slot slots[8];
static HexSocketOps ops;
static int ready, serial;
static int secure_serial;
static HexSocketServerOps server;
static HexSocketMulticastOps multicast;
static HexSocketPollOps polling;
static HexSocketOptionOps options;
static HexSocketConnectOps connecting;
int hex_sockets_init(uint32_t version, const HexSocketOps *value) {
  for (int i = 0; i < 8; i++)
    if (slots[i].token)
      return LIMIT;
  if (version != 1 || !value || !value->open || !value->close || !value->bind ||
      !value->connect || !value->send || !value->receive || !value->send_to ||
      !value->receive_from || !value->endpoint || !value->available ||
      !value->shutdown)
    return ARG;
  ops = *value;
  server = (HexSocketServerOps){0};
  multicast = (HexSocketMulticastOps){0};
  polling = (HexSocketPollOps){0};
  options = (HexSocketOptionOps){0};
  connecting = (HexSocketConnectOps){0};
  ready = 1;
  return 0;
}
int hex_socket_server_init(uint32_t version, const HexSocketServerOps *value) {
  if (!ready)
    return UNSUPPORTED;
  for (int i = 0; i < 8; i++)
    if (slots[i].token)
      return LIMIT;
  if (version != 1 || !value || !value->listen || !value->accept)
    return ARG;
  server = *value;
  return 0;
}
static Slot *find(int token) {
  for (int i = 0; i < 8; i++)
    if (token > 0 && slots[i].token == token)
      return &slots[i];
  return NULL;
}
static Slot *get(int token) {
  Slot *s = find(token);
  return s && !s->quarantine && !s->secure ? s : NULL;
}
static int access_error(int token) {
  Slot *s = find(token);
  return s && s->secure ? -10035 : HANDLE;
}
static int close_slot(Slot *s) {
  int e = ops.close(s->native);
  if (e < 0) {
    s->quarantine = 1;
    return e;
  }
  *s = (Slot){0};
  return 0;
}
static int endpoint(const void *address, int family, uint32_t scope, int port) {
  return address && (family == 2 || family == 23) &&
         (family == 23 || scope == 0) && port >= 0 && port <= 65535;
}
static int range(const void *p, int offset, int count, int timeout) {
  return timeout >= 0 && offset >= 0 && count >= 0 &&
         offset <= INT_MAX - count && (!count || p);
}
int32_t hex_socket_open(int32_t family, int32_t type, int32_t protocol) {
  if (family != 2 && family != 23)
    return -10047;
  if ((type != 1 || (protocol != 0 && protocol != 6)) &&
      (type != 2 || (protocol != 0 && protocol != 17)))
    return -10043;
  if (!ready)
    return UNSUPPORTED;
  if (serial == INT_MAX)
    return LIMIT;
  Slot *s = NULL;
  for (int i = 0; i < 8; i++) {
    if (slots[i].quarantine) {
      int e = close_slot(&slots[i]);
      if (e < 0)
        return e;
    }
    if (!slots[i].token && !s)
      s = &slots[i];
  }
  if (!s)
    return LIMIT;
  uintptr_t h = 0;
  int e = ops.open(family, type, protocol, &h);
  if (e < 0)
    return e;
  *s = (Slot){.token = ++serial, .family = family, .type = type, .native = h};
  return s->token;
}
int32_t hex_socket_close(int32_t token) {
  Slot *s = find(token);
  if (!s)
    return token > 0 && token <= serial ? 0 : HANDLE;
  if (s->secure)
    return -10035;
  return close_slot(s);
}
int32_t hex_socket_bind(int32_t token, const uint8_t *a, int32_t family,
                        uint32_t scope, int32_t port) {
  Slot *s = get(token);
  if (!s)
    return access_error(token);
  if (s->family != family || !endpoint(a, family, scope, port))
    return ARG;
  return ops.bind(s->native, a, family, scope, port);
}
int32_t hex_socket_connect(int32_t token, const uint8_t *a, int32_t family,
                           uint32_t scope, int32_t port) {
  Slot *s = get(token);
  if (!s)
    return access_error(token);
  if (s->family != family || !endpoint(a, family, scope, port))
    return ARG;
  int result = ops.connect(s->native, a, family, scope, port);
  if (result >= 0)
    s->connected = 1;
  return result;
}
int32_t hex_socket_send(int32_t token, const uint8_t *p, int32_t offset,
                        int32_t count, int32_t flags, int32_t timeout) {
  Slot *s = get(token);
  if (!s)
    return access_error(token);
  if (!range(p, offset, count, timeout))
    return ARG;
  int n = ops.send(s->native, count ? p + offset : p, count, flags, timeout);
  return n > count ? IO : n;
}
int32_t hex_socket_receive(int32_t token, uint8_t *p, int32_t offset,
                           int32_t count, int32_t flags, int32_t timeout) {
  Slot *s = get(token);
  if (!s)
    return access_error(token);
  if (!range(p, offset, count, timeout))
    return ARG;
  int n = ops.receive(s->native, count ? p + offset : p, count, flags, timeout);
  return n > count ? IO : n;
}
int32_t hex_socket_send_to(int32_t token, const uint8_t *p, int32_t offset,
                           int32_t count, int32_t flags, const uint8_t *a,
                           int32_t family, uint32_t scope, int32_t port,
                           int32_t timeout) {
  Slot *s = get(token);
  if (!s)
    return access_error(token);
  if (s->family != family || !range(p, offset, count, timeout) ||
      !endpoint(a, family, scope, port))
    return ARG;
  int n = ops.send_to(s->native, count ? p + offset : p, count, flags, a,
                      family, scope, port, timeout);
  return n > count ? IO : n;
}
int32_t hex_socket_receive_from(int32_t token, uint8_t *p, int32_t offset,
                                int32_t count, int32_t flags, uint8_t *a,
                                int32_t *family, uint32_t *scope, int32_t *port,
                                int32_t timeout) {
  Slot *s = get(token);
  if (!s)
    return access_error(token);
  if (!range(p, offset, count, timeout) || !a || !family || !scope || !port)
    return ARG;
  int native_family = 0, native_port = 0;
  int n = ops.receive_from(s->native, count ? p + offset : p, count, flags, a,
                           &native_family, scope, &native_port, timeout);
  if (n >= 0) {
    *family = native_family;
    *port = native_port;
  }
  if (n >= 0 && (n > count || *family != s->family ||
                 !endpoint(a, *family, *scope, *port)))
    return IO;
  return n;
}
int32_t hex_socket_endpoint(int32_t token, int32_t remote, uint8_t *a,
                            int32_t *family, uint32_t *scope, int32_t *port) {
  Slot *s = get(token);
  if (!s)
    return access_error(token);
  if (!a || !family || !scope || !port || (remote != 0 && remote != 1))
    return ARG;
  int native_family = 0, native_port = 0;
  int e =
      ops.endpoint(s->native, remote, a, &native_family, scope, &native_port);
  if (e >= 0) {
    *family = native_family;
    *port = native_port;
  }
  if (e >= 0 && (*family != s->family || !endpoint(a, *family, *scope, *port)))
    return IO;
  return e;
}
int32_t hex_socket_available(int32_t token) {
  Slot *s = get(token);
  return s ? ops.available(s->native) : access_error(token);
}
int32_t hex_socket_shutdown(int32_t token, int32_t how) {
  Slot *s = get(token);
  if (!s)
    return access_error(token);
  if (how < 0 || how > 2)
    return ARG;
  int result = ops.shutdown(s->native, how);
  if (result >= 0)
    s->connected = 0;
  return result;
}
int32_t hex_socket_listen(int32_t token, int32_t backlog) {
  Slot *s = get(token);
  if (!s)
    return access_error(token);
  if (backlog < 0)
    return ARG;
  if (!server.listen || s->type != 1)
    return -10045;
  return server.listen(s->native, backlog);
}
int32_t hex_socket_accept(int32_t token, int32_t timeout) {
  Slot *parent = get(token);
  if (!parent)
    return access_error(token);
  if (timeout < 0)
    return ARG;
  if (!server.accept || parent->type != 1)
    return -10045;
  if (serial == INT_MAX)
    return LIMIT;
  Slot *slot = NULL;
  for (int i = 0; i < 8; i++) {
    if (slots[i].quarantine) {
      int e = close_slot(&slots[i]);
      if (e < 0)
        return e;
    }
    if (!slots[i].token && !slot)
      slot = &slots[i];
  }
  if (!slot)
    return LIMIT;
  uintptr_t h = 0;
  int e = server.accept(parent->native, timeout, &h);
  if (e < 0)
    return e;
  *slot = (Slot){.token = ++serial,
                 .family = parent->family,
                 .type = parent->type,
                 .connected = 1,
                 .native = h};
  return slot->token;
}

static Slot *lease(int token) {
  for (int i = 0; i < 8; i++)
    if (token > 0 && slots[i].secure == token && !slots[i].quarantine)
      return &slots[i];
  return NULL;
}
int32_t hex_socket_tls_acquire(int32_t token) {
  Slot *s = find(token);
  if (!s || s->quarantine)
    return HANDLE;
  if (s->secure)
    return -10035;
  if (s->type != 1)
    return -10045;
  if (!s->connected)
    return -10057;
  if (secure_serial == INT_MAX)
    return LIMIT;
  s->secure = ++secure_serial;
  return s->secure;
}
int32_t hex_socket_tls_release(int32_t token) {
  Slot *s = lease(token);
  if (!s)
    return HANDLE;
  s->secure = 0;
  return 0;
}
int32_t hex_socket_tls_send(int32_t token, const uint8_t *data, int32_t count,
                            int32_t timeout) {
  Slot *s = lease(token);
  if (!s)
    return HANDLE;
  if (timeout <= 0 || !range(data, 0, count, timeout))
    return ARG;
  int n = ops.send(s->native, data, count, 0, timeout);
  return n > count ? IO : n;
}
int32_t hex_socket_tls_receive(int32_t token, uint8_t *data, int32_t count,
                               int32_t timeout) {
  Slot *s = lease(token);
  if (!s)
    return HANDLE;
  if (timeout <= 0 || !range(data, 0, count, timeout))
    return ARG;
  int n = ops.receive(s->native, data, count, 0, timeout);
  return n > count ? IO : n;
}
int32_t hex_socket_tls_readable(int32_t token, int32_t microseconds) {
  Slot *s = find(token);
  if (!s || s->quarantine || !s->secure)
    return HANDLE;
  if (microseconds < 0)
    return ARG;
  if (!polling.poll)
    return UNSUPPORTED;
  int n = polling.poll(s->native, microseconds, 0);
  return n > 1 ? IO : n;
}
int32_t hex_socket_tls_available(int32_t token) {
  Slot *s = lease(token);
  return s ? ops.available(s->native) : HANDLE;
}

int hex_socket_multicast_init(uint32_t version,
                              const HexSocketMulticastOps *value) {
  if (!ready)
    return UNSUPPORTED;
  for (int i = 0; i < 8; i++)
    if (slots[i].token)
      return LIMIT;
  if (version != 1 || !value || !value->change)
    return ARG;
  multicast = *value;
  return 0;
}
int32_t hex_socket_multicast(int32_t token, int32_t join, const uint8_t *group,
                             int32_t family, uint32_t interface_index) {
  Slot *s = get(token);
  if (!s)
    return access_error(token);
  if (!group || (join != 0 && join != 1) || s->family != family ||
      (family != 2 && family != 23) ||
      (family == 2 && (interface_index || group[0] < 224 || group[0] > 239)) ||
      (family == 23 && group[0] != 255))
    return ARG;
  if (s->type != 2)
    return -10045;
  return multicast.change
             ? multicast.change(s->native, join, group, family, interface_index)
             : UNSUPPORTED;
}

int hex_socket_poll_init(uint32_t version, const HexSocketPollOps *value) {
  if (!ready)
    return UNSUPPORTED;
  for (int i = 0; i < 8; i++)
    if (slots[i].token)
      return LIMIT;
  if (version != 1 || !value || !value->poll)
    return ARG;
  polling = *value;
  return 0;
}
int32_t hex_socket_poll(int32_t token, int32_t microseconds, int32_t mode) {
  Slot *s = get(token);
  if (!s)
    return access_error(token);
  if (microseconds < -1 || mode < 0 || mode > 2)
    return ARG;
  if (!polling.poll)
    return UNSUPPORTED;
  int n = polling.poll(s->native, microseconds, mode);
  return n > 1 ? IO : n;
}

int hex_socket_options_init(uint32_t version,const HexSocketOptionOps *value) {
  if(!ready)return UNSUPPORTED;
  for(int i=0;i<8;i++)if(slots[i].token)return LIMIT;
  if(version!=1 || !value || !value->set_boolean)return ARG;
  options=*value;return 0;
}
int32_t hex_socket_set_boolean_option(int32_t token,int32_t level,int32_t name,int32_t value) {
  Slot *s=get(token);if(!s)return access_error(token);
  if(value!=0 && value!=1)return ARG;
  if(!((level==65535 && (name==4 || name==8)) || (level==6 && name==1 && s->type==1)))return -10042;
  if(!options.set_boolean)return UNSUPPORTED;
  int n=options.set_boolean(s->native,level,name,value);
  return n>0?IO:n;
}

int hex_socket_connect_init(uint32_t version, const HexSocketConnectOps *value) {
  if (!ready)
    return UNSUPPORTED;
  for (int i = 0; i < 8; i++)
    if (slots[i].token)
      return LIMIT;
  if (version != 1 || !value || !value->begin || !value->finish)
    return ARG;
  connecting = *value;
  return 0;
}
static int connect_state(Slot *s, int state) {
  if (state == 0)
    s->connected = 1;
  return state > 1 ? IO : state;
}
int32_t hex_socket_connect_begin(int32_t token, const uint8_t *a,
                                 int32_t family, uint32_t scope, int32_t port) {
  Slot *s = get(token);
  if (!s)
    return access_error(token);
  if (s->family != family || !endpoint(a, family, scope, port))
    return ARG;
  if (!connecting.begin)
    return UNSUPPORTED;
  return connect_state(s, connecting.begin(s->native, a, family, scope, port));
}
int32_t hex_socket_connect_finish(int32_t token) {
  Slot *s = get(token);
  if (!s)
    return access_error(token);
  if (!connecting.finish)
    return UNSUPPORTED;
  return connect_state(s, connecting.finish(s->native));
}
