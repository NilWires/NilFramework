/* Included by port_devices.c: shares private registry, never compile
 * separately. */
typedef struct {
  int ticket, kind, bus, bits, wc, rc, operation, cancel, timed_out;
  int64_t started;
  HxAsyncResult result;
  void *sdk;
  void *read;
} Async;
/* SDK staging is borrowed only for the immediate terminal copy; no callbacks
   or starts may intervene between poll and read. */
static Async operations[4];
static int async_serial;
static int any_async(void) {
  for (int j = 0; j < 4; j++)
    if (operations[j].ticket)
      return 1;
  return 0;
}
static Async *async_find(int ticket) {
  for (int j = 0; j < 4; j++)
    if (ticket > 0 && operations[j].ticket == ticket)
      return &operations[j];
  return NULL;
}
static int async_start(int h, int kind, const void *w, int wo, int wc, void *r,
                       int ro, int rc, int op, int bits) {
  Device *d = lookup(kind ? i2c : spi, h);
  if (!d)
    return HX_HANDLE;
  if (busy[kind][d->bus])
    return HX_BUSY;
  if ((bits != 8 && bits != 16) || wo < 0 || ro < 0 || wc < 0 || rc < 0 ||
      wc > 512 / (bits / 8) || rc > 512 / (bits / 8) ||
      wo > INT_MAX / (bits / 8) - wc || ro > INT_MAX / (bits / 8) - rc ||
      (!w && wc) || (!r && rc) || op < 0 || op > 2 || (op == 0 && rc) ||
      (op == 1 && wc))
    return HX_ARGUMENT;
  if (!kind &&
      (bits != d->bits || (op == 2 && (wc != rc || d->configuration != 0)) ||
       (op != 0 && (d->configuration == 2 || cfg.spi[d->bus].miso < 0))))
    return HX_UNSUPPORTED;
  Async *a = NULL;
  for (int j = 0; j < 4; j++)
    if (!operations[j].ticket) {
      a = &operations[j];
      break;
    }
  if (!a || async_serial == INT_MAX)
    return HX_LIMIT;
  a->kind = kind;
  a->bus = d->bus;
  a->bits = bits;
  a->wc = wc;
  a->rc = rc;
  a->operation = op;
  a->read = rc ? (uint8_t *)r + ro * (bits / 8) : NULL;
  a->started = hex_clock_ticks();
  a->cancel = 0;
  a->timed_out = 0;
  a->sdk = NULL;
  a->result = (HxAsyncResult){0, 0, 0};
  const uint8_t *src = wc ? (const uint8_t *)w + wo * (bits / 8) : NULL;
  if (wc || rc) {
    int e = hx_async_start(&cfg, d->native, kind, d->address, src, wc, a->read,
                           rc, op, bits, &a->sdk);
    if (e < 0)
      return e;
    busy[kind][d->bus] = 1;
  } else
    a->result = (HxAsyncResult){1, kind ? 1 : 0, 0};
  a->ticket = ++async_serial;
  return a->ticket;
}
int hex_port_spi_start(int h, const void *w, int wo, int wc, void *r, int ro,
                       int rc, int op, int bits) {
  return async_start(h, 0, w, wo, wc, r, ro, rc, op, bits);
}
int hex_port_i2c_start(int h, const uint8_t *w, int wo, int wc, uint8_t *r,
                       int ro, int rc, int op) {
  return async_start(h, 1, w, wo, wc, r, ro, rc, op, 8);
}
int hex_port_async_poll(int ticket, HxAsyncResult *out) {
  Async *a = async_find(ticket);
  if (!a)
    return HX_HANDLE;
  if (!out)
    return HX_ARGUMENT;
  if (a->result.state == 0) {
    int result = 0, count = 0;
    int e = hx_async_poll(a->sdk, &result, &count);
    if (e < 0)
      return e;
    if (!e && !a->timed_out &&
        hex_clock_ticks() - a->started >= (int64_t)cfg.timeout_ms * 10000) {
      a->timed_out = 1;
      (void)hx_async_cancel(a->sdk);
    }
    if (e == 1) {
      busy[a->kind][a->bus] = 0;
      if (a->cancel)
        a->result = (HxAsyncResult){3, -10, 0};
      else if (a->timed_out)
        /* I2C reports the transfer status used by every backend (2 = clock
           stretch/bus timeout); SPI has no status channel and keeps the error. */
        a->result = (HxAsyncResult){2, a->kind ? 2 : HX_TIMEOUT, 0};
      else if (result < 0 || (a->kind && result != 1))
        a->result = (HxAsyncResult){2, result, 0};
      else {
        hx_async_read(a->sdk, a->read, a->rc * (a->bits / 8));
        a->result = (HxAsyncResult){1, result, count};
      }
    }
  }
  *out = a->result;
  return 0;
}
int hex_port_async_cancel(int ticket) {
  Async *a = async_find(ticket);
  if (!a)
    return HX_HANDLE;
  if (a->result.state)
    return 0;
  a->cancel = 1;
  return hx_async_cancel(a->sdk);
}
int hex_port_async_release(int ticket) {
  Async *a = async_find(ticket);
  if (!a)
    return HX_HANDLE;
  HxAsyncResult r;
  int e = hex_port_async_poll(ticket, &r);
  if (e < 0)
    return e;
  if (!r.state)
    return HX_BUSY;
  a->ticket = 0;
  return 0;
}

int32_t hex_gpio_irq_configure(int32_t p, int32_t events) {
  if (!allowed(p) || owner[p] != 1)
    return HX_HANDLE;
  if (events < 0 || events > 3 || (events && modes[p] >= 3))
    return HX_ARGUMENT;
  if (irq_serial == INT_MAX)
    return HX_LIMIT;
  /* Disarm software first: late old hardware IRQs cannot publish new events. */
  uintptr_t lock = hx_irq_lock(0);
  int old = irq_events[p];
  irq_events[p] = 0;
  hx_irq_unlock(lock, 0);
  int e = hx_gpio_irq(&cfg, p, events, modes[p]);
  lock = hx_irq_lock(0);
  if (e < 0) {
    irq_events[p] = old;
    hx_irq_unlock(lock, 0);
    return e;
  }
  irq_generation[p] = ++irq_serial;
  irq_events[p] = events;
  int token = irq_generation[p];
  hx_irq_unlock(lock, 0);
  return token;
}
void hex_port_gpio_edge(int p, int level) {
  uintptr_t lock = hx_irq_lock(1);
  /* With one edge armed, the hardware trigger itself identifies the edge: the
     level sampled by a late handler may already belong to the end of a short
     pulse. Only a both-edge subscription has to classify by sampled level, so
     there a pulse shorter than the handler latency reports its trailing edge. */
  int armed = p >= 0 && p < HX_PINS ? irq_events[p] : 0;
  int edge = armed == 1 || armed == 2 ? armed : level ? 1 : 2;
  if (armed & edge) {
    if (edge_count == 32) {
      if (dropped < INT_MAX)
        dropped++;
    } else {
      edges[edge_write] = (Edge){p, edge, irq_generation[p],hex_clock_ticks()};
      edge_write = (edge_write + 1) % 32;
      edge_count++;
    }
  }
  hx_irq_unlock(lock, 1);
}
int32_t hex_gpio_irq_poll(int32_t *p, int32_t *edge, int32_t *generation) {
  int64_t timestamp;
  return hex_gpio_irq_poll_timed(p,edge,generation,&timestamp);
}
int32_t hex_gpio_irq_poll_timed(int32_t *p, int32_t *edge, int32_t *generation,int64_t *timestamp) {
  if (!p || !edge || !generation || !timestamp)
    return HX_ARGUMENT;
  uintptr_t lock = hx_irq_lock(0);
  while (edge_count) {
    Edge e = edges[edge_read];
    edge_read = (edge_read + 1) % 32;
    edge_count--;
    if (e.generation == irq_generation[e.pin] && irq_events[e.pin]) {
      *p = e.pin;
      *edge = e.edge;
      *generation = e.generation;
      *timestamp = e.timestamp;
      hx_irq_unlock(lock, 0);
      return 1;
    }
  }
  hx_irq_unlock(lock, 0);
  return 0;
}
int32_t hex_gpio_irq_dropped(void) {
  uintptr_t lock = hx_irq_lock(0);
  int n = dropped;
  hx_irq_unlock(lock, 0);
  return n;
}
