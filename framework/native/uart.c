#include "uart_internal.h"
#include <limits.h>
#ifndef HEX_UART_PORTS
#define HEX_UART_PORTS 4
#endif
#ifndef HEX_UART_RX_BYTES
#define HEX_UART_RX_BYTES 1024
#endif
_Static_assert(HEX_UART_PORTS > 0 && HEX_UART_PORTS <= 4,
               "UART port budget must be 1..4");
_Static_assert(HEX_UART_RX_BYTES >= 256 && HEX_UART_RX_BYTES <= 4096,
               "UART RX budget must be 256..4096");
typedef struct {
  volatile int token, quarantine, poison;
  int route, head, count, errors, dropped, watch, pending_watch;
  uint64_t sequence, notified;
  HexUartSettings settings;
  HexUartState sdk;
  uint8_t rx[HEX_UART_RX_BYTES];
} Port;
static HexUartRoute routes[HEX_UART_PORTS];
static Port ports[HEX_UART_PORTS];
static int count, epoch, serial;
#if defined(NILFRAMEWORK_ESP32)
static int32_t uart_function(int32_t,int32_t,int32_t);
extern int hex_devices_install_uart_router(int32_t (*)(int32_t,int32_t,int32_t));
#endif
static int ready(void) {
  int e = hex_devices_epoch();
  return e < 0 ? e : !epoch || epoch != e ? UX_HANDLE : 0;
}
static Port *find(int token) {
  for (int i = 0; i < HEX_UART_PORTS; i++)
    if (token > 0 && ports[i].token == token)
      return &ports[i];
  return NULL;
}
static int live(void) {
  for (int i = 0; i < HEX_UART_PORTS; i++)
    if (ports[i].token || ports[i].quarantine)
      return 1;
  return 0;
}
static int pin(const HexUartRoute *r, int i) {
  return i == 0 ? r->tx : i == 1 ? r->rx : i == 2 ? r->rts : r->cts;
}
static void release(Port *p) {
  for (int i = 0; i < 4; i++) {
    int n = pin(&routes[p->route], i);
    if (n >= 0)
      hex_devices_release_uart(n);
  }
  *p = (Port){0};
}
int hex_uart_init(const HexUartConfig *c) {
  int e = hex_devices_epoch();
  if (e < 0)
    return e;
  if (live())
    return UX_BUSY;
  if (!c || c->version != 1 || c->count < 0 || c->count > HEX_UART_PORTS ||
      (!c->routes && c->count))
    return UX_ARGUMENT;
  for (int i = 0; i < c->count; i++) {
    const HexUartRoute *r = &c->routes[i];
    if (r->unit < 0 || r->tx < 0 || r->rx < 0 || r->rts < -1 || r->cts < -1 ||
        hx_uart_route(r) < 0)
      return UX_ARGUMENT;
    for (int j = 0; j < 4; j++) {
      int n = pin(r, j);
      if (n < 0)
        continue;
      if (hex_devices_pin_allowed(n) != 1)
        return UX_ARGUMENT;
      for (int k = 0; k < j; k++)
        if (n == pin(r, k))
          return UX_ARGUMENT;
    }
    for (int j = 0; j < i; j++)
      if (hx_uart_same(r, &c->routes[j]))
        return UX_ARGUMENT;
  }
  for (int i = 0; i < c->count; i++)
    routes[i] = c->routes[i];
  count = c->count;
  epoch = e;
#if defined(NILFRAMEWORK_ESP32)
  return hex_devices_install_uart_router(uart_function);
#else
  return 0;
#endif
}
int hex_uart_recover(void) {
  int e = ready();
  if (e < 0)
    return e;
  for (int i = 0; i < HEX_UART_PORTS; i++)
    if (ports[i].quarantine) {
      e = hx_uart_close(&routes[ports[i].route], &ports[i].sdk);
      if (e < 0)
        return e;
      release(&ports[i]);
    }
  return 0;
}
int hex_uart_deinit(void) {
  int e = hex_uart_recover();
  if (e < 0)
    return e;
  if (live())
    return UX_BUSY;
  epoch = count = 0;
  return 0;
}
int32_t hex_uart_count(void) {
  int e = ready();
  return e < 0 ? e : count;
}
#if defined(NILFRAMEWORK_ESP32)
extern int hex_devices_pin_busy(int);
static int32_t uart_function(int32_t function,int32_t value,int32_t write){
 int e=ready();if(e<0)return UX_UNSUPPORTED;
 unsigned kind=(unsigned)function>>16,ordinal=(((unsigned)function>>8)&255),signal=(unsigned)function&255;
 if(kind!=3 || ordinal<1 || ordinal>(unsigned)count || signal>3)return UX_UNSUPPORTED;
 int index=(int)ordinal-1;if(write==0)return pin(&routes[index],(int)signal);
 if(write!=1 || hex_devices_pin_allowed(value)!=1)return UX_ARGUMENT;
 if(live())return UX_BUSY;
 e=hex_devices_pin_busy(value);if(e<0)return e;if(e)return UX_BUSY;
 HexUartRoute next=routes[index];if(signal==0)next.tx=value;else if(signal==1)next.rx=value;else if(signal==2)next.rts=value;else next.cts=value;
 if(hx_uart_route(&next)<0)return UX_ARGUMENT;
 for(int i=0;i<4;i++)for(int j=0;j<i;j++)if(pin(&next,i)>=0 && pin(&next,i)==pin(&next,j))return UX_ARGUMENT;
 for(int i=0;i<count;i++)if(i!=index)for(int j=0;j<4;j++)if(pin(&routes[i],j)==value)return UX_BUSY;
 routes[index]=next;return 0;
}
#endif
static int validate(int index, const HexUartSettings *s) {
  int e = ready();
  if (e < 0)
    return e;
  if (index < 0 || index >= count || s->baud <= 0 || s->parity < 0 ||
      s->parity > 2 || s->bits < 5 || s->bits > 8 || s->stop < 1 ||
      s->stop > 3 || s->size < 1 || s->size > HEX_UART_RX_BYTES ||
      s->invert < 0 || s->invert > 1)
    return UX_ARGUMENT;
  if (s->handshake != 0 && s->handshake != 2)
    return UX_UNSUPPORTED;
  if (s->handshake == 2 && (routes[index].rts < 0 || routes[index].cts < 0))
    return UX_UNSUPPORTED;
  return hx_uart_validate(&routes[index], s);
}
#define SETTINGS                                                               \
  HexUartSettings s = {baud, parity, bits, stop, handshake, invert, size}
int32_t hex_uart_validate(int32_t index, int32_t baud, int32_t parity,
                          int32_t bits, int32_t stop, int32_t handshake,
                          int32_t invert, int32_t size) {
  SETTINGS;
  return validate(index, &s);
}
int32_t hex_uart_open(int32_t index, int32_t baud, int32_t parity, int32_t bits,
                      int32_t stop, int32_t handshake, int32_t invert,
                      int32_t size) {
  SETTINGS;
  int e = validate(index, &s);
  if (e < 0)
    return e;
  if (serial == INT_MAX)
    return UX_LIMIT;
  int slot = -1;
  for (int i = 0; i < HEX_UART_PORTS; i++) {
    if ((ports[i].token || ports[i].quarantine) && ports[i].route == index)
      return UX_BUSY;
    if (!ports[i].token && !ports[i].quarantine && slot < 0)
      slot = i;
  }
  if (slot < 0)
    return UX_LIMIT;
  const HexUartRoute *r = &routes[index];
  int i;
  for (i = 0; i < 4; i++) {
    int n = pin(r, i);
    if (n >= 0 && (e = hex_devices_claim_uart(n)) < 0)
      break;
  }
  if (i < 4) {
    for (int j = 0; j < i; j++)
      if (pin(r, j) >= 0)
        hex_devices_release_uart(pin(r, j));
    return e;
  }
  Port *p = &ports[slot];
  *p = (Port){.token = ++serial, .route = index, .settings = s};
  p->sdk.token = p->token;
  e = hx_uart_open(r, &p->sdk, &s);
  if (e < 0) {
    if (hx_uart_close(r, &p->sdk) < 0) {
      p->quarantine = 1;
      p->poison = 1;
      return UX_CLEANUP;
    }
    release(p);
    return e;
  }
  return p->token;
}
int32_t hex_uart_configure(int32_t token, int32_t baud, int32_t parity,
                           int32_t bits, int32_t stop, int32_t handshake,
                           int32_t invert, int32_t size) {
  SETTINGS;
  int e = ready();
  if (e < 0)
    return e;
  Port *p = find(token);
  if (!p)
    return UX_HANDLE;
  if (p->poison)
    return UX_IO;
  if (size != p->settings.size)
    return UX_ARGUMENT;
  e = validate(p->route, &s);
  if (e < 0)
    return e;
  e = hx_uart_busy(&routes[p->route], &p->sdk);
  if (e > 0)
    return UX_BUSY;
  if (e < 0) {
    p->poison = 1;
    return e;
  }
  e = hx_uart_configure(&routes[p->route], &p->sdk, &s);
  if (e < 0) {
    p->poison = 1;
    return e;
  }
  p->settings = s;
  return 0;
}
int32_t hex_uart_close(int32_t token) {
  int e = ready();
  if (e < 0)
    return e;
  Port *p = find(token);
  if (!p)
    return UX_HANDLE;
  e = hx_uart_close(&routes[p->route], &p->sdk);
  if (e < 0) {
    p->poison = 1;
    return e;
  }
  release(p);
  return 0;
}
static void push_rx(int token, int byte, int errors, int isr) {
  uintptr_t lock = hx_uart_lock(isr);
  Port *p = find(token);
  if (p && !p->quarantine && !p->poison) {
    p->sequence++;
    if (errors) {
      p->errors |= errors;
      if (errors & HEX_UART_DRIVER)
        p->poison = 1;
    } else if (p->count == p->settings.size) {
      if (p->dropped < INT_MAX)
        p->dropped++;
      p->errors |= HEX_UART_OVERFLOW;
    } else {
      p->rx[(p->head + p->count) % p->settings.size] = (uint8_t)byte;
      p->count++;
      if (p->watch && byte == p->watch)
        p->pending_watch = 1;
    }
  }
  hx_uart_unlock(lock, isr);
}
void hex_uart_rx(int token, int byte, int errors) {
  push_rx(token, byte, errors, 1);
}
void hex_uart_rx_owner(int token, int byte, int errors) {
  push_rx(token, byte, errors, 0);
}
static Port *service(int token, int *error) {
  *error = ready();
  if (*error < 0)
    return NULL;
  Port *p = find(token);
  if (!p) {
    *error = UX_HANDLE;
    return NULL;
  }
  if (p->poison) {
    *error = UX_IO;
    return NULL;
  }
  hx_uart_service(&routes[p->route], &p->sdk);
  if (p->poison) {
    *error = UX_IO;
    return NULL;
  }
  return p;
}
int32_t hex_uart_status(int32_t token, int32_t field) {
  int e;
  Port *p = service(token, &e);
  if (!p)
    return e;
  if (field == 1)
    return hx_uart_busy(&routes[p->route], &p->sdk);
  uintptr_t lock = hx_uart_lock(0);
  e = field == 0 ? p->count : field == 2 ? p->dropped : UX_ARGUMENT;
  hx_uart_unlock(lock, 0);
  return e;
}
static int read_buffer(int token, uint8_t *b, int offset, int n, int consume) {
  if (offset < 0 || n < 0 || offset > INT_MAX - n || (!b && n))
    return UX_ARGUMENT;
  int e;
  Port *p = service(token, &e);
  if (!p)
    return e;
  uintptr_t lock = hx_uart_lock(0);
  if (p->errors) {
    p->errors = 0;
    hx_uart_unlock(lock, 0);
    return UX_IO;
  }
  int available = p->count;
  if (n > available)
    n = available;
  int copied = 0;
  while (copied < n) {
    uint8_t value = p->rx[(p->head + copied) % p->settings.size];
    b[offset + copied++] = value;
    if (consume && p->watch && value == p->watch)
      break;
  }
  if (consume) {
    p->head = (p->head + copied) % p->settings.size;
    p->count -= copied;
  }
  hx_uart_unlock(lock, 0);
  return copied;
}
int32_t hex_uart_read(int32_t token, uint8_t *b, int32_t offset, int32_t n) {
  return read_buffer(token, b, offset, n, 1);
}
int32_t hex_uart_peek(int32_t token, uint8_t *b, int32_t offset, int32_t n) {
  return read_buffer(token, b, offset, n, 0);
}
int32_t hex_uart_consume(int32_t token, int32_t n) {
  int e;
  Port *p = service(token, &e);
  if (!p)
    return e;
  uintptr_t lock = hx_uart_lock(0);
  if (n < 0 || n > p->count)
    e = UX_ARGUMENT;
  else {
    p->head = (p->head + n) % p->settings.size;
    p->count -= n;
    e = 0;
  }
  hx_uart_unlock(lock, 0);
  return e;
}
int32_t hex_uart_write(int32_t token, const uint8_t *b, int32_t offset,
                       int32_t n) {
  if (offset < 0 || n < 0 || offset > INT_MAX - n || (!b && n))
    return UX_ARGUMENT;
  int e;
  Port *p = service(token, &e);
  if (!p)
    return e;
  if (!n)
    return 0;
  if (n > 32)
    n = 32;
  e = hx_uart_write(&routes[p->route], &p->sdk, b + offset, n);
  if (e < 0 || e > n) {
    p->poison = 1;
    return UX_IO;
  }
  return e;
}
int32_t hex_uart_control(int32_t token, int32_t field, int32_t value) {
  int e;
  Port *p = service(token, &e);
  if (!p)
    return e;
  uintptr_t lock = hx_uart_lock(0);
  if (field == 0 && value >= 0 && value <= 255) {
    p->watch = value;
    p->pending_watch = 0;
    e = 0;
  } else
    e = field == 1 ? 0 : UX_ARGUMENT;
  if (!e)
    p->sequence++;
  hx_uart_unlock(lock, 0);
  return e;
}
int32_t hex_uart_events(int32_t token, int32_t threshold) {
  int e;
  Port *p = service(token, &e);
  if (!p)
    return e;
  if (threshold < 1)
    return UX_ARGUMENT;
  uintptr_t lock = hx_uart_lock(0);
  e = 0;
  if (p->sequence != p->notified &&
      (p->pending_watch || p->count >= threshold || p->errors)) {
    e = p->pending_watch ? 2 : 1;
    p->notified = p->sequence;
    p->pending_watch = 0;
  }
  hx_uart_unlock(lock, 0);
  return e;
}
void hex_uart_wait(void) { hx_uart_wait(); }
