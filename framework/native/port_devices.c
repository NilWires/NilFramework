#include "nilframework_port.h"
#include <limits.h>
static HxPortConfig cfg;
static int ready, serial;
static int analog_epoch;
/* Private tags: modes 0..7; GPIO 1, buses 20..31/100, analog 200, UART 201,
   DAC 202, borrowed read-only GPIO 203. */
static uint8_t modes[HX_PINS], owner[HX_PINS];
typedef struct {
  int handle, bus, cs, bits, configuration, address, clock, mode, flow, active;
  void *native;
} Device;
static Device spi[HX_DEVICES], i2c[HX_DEVICES];
static int busy[2][HX_BUSES];
#if defined(NILFRAMEWORK_ESP32)
static uint8_t slave_held[HX_BUSES];
static int32_t (*uart_router)(int32_t,int32_t,int32_t);
static int32_t (*analog_router)(int32_t,int32_t,int32_t);
int hex_devices_install_uart_router(int32_t (*router)(int32_t,int32_t,int32_t)){if(!ready || !router)return HX_ARGUMENT;uart_router=router;return 0;}
int hex_devices_install_analog_router(int32_t (*router)(int32_t,int32_t,int32_t)){if(!ready || !router)return HX_ARGUMENT;analog_router=router;return 0;}
int32_t hex_esp32_uart_function(int32_t function,int32_t pin,int32_t write){return ready && uart_router?uart_router(function,pin,write):HX_UNSUPPORTED;}
int32_t hex_esp32_analog_function(int32_t function,int32_t pin,int32_t write){return ready && analog_router?analog_router(function,pin,write):HX_UNSUPPORTED;}
#endif
static uint8_t irq_events[HX_PINS];
static int irq_generation[HX_PINS], irq_serial;
typedef struct {
  uint8_t pin, edge;
  int generation;
  int64_t timestamp;
} Edge;
static Edge edges[32];
static unsigned edge_read, edge_write, edge_count;
static int dropped;
static int any_async(void);

static int allowed(int p) {
  return ready && p >= 0 && p < cfg.pin_count &&
         (cfg.allowed[p / 32] & (UINT32_C(1) << (p % 32)));
}
static int refs(Device *d, int bus) {
  int n = 0;
  for (int j = 0; j < HX_DEVICES; j++)
    n += d[j].handle && d[j].bus == bus;
  return n;
}
static int live(void) {
#if defined(NILFRAMEWORK_ESP32)
  for(int b=0;b<HX_BUSES;b++)if(slave_held[b])return 1;
#endif
  for (int p = 0; p < HX_PINS; p++)
    if (owner[p] == 1 || owner[p] == 200 || owner[p] == 201 || owner[p] == 202 || owner[p] == 203)
      return 1;
  for (int j = 0; j < HX_DEVICES; j++)
    if (spi[j].handle || i2c[j].handle)
      return 1;
  return 0;
}
static int claim(int p, int id) {
  if (p < 0)
    return 0;
  if (!allowed(p))
    return HX_ARGUMENT;
  if (owner[p] && owner[p] != id)
    return HX_BUSY;
  return 0;
}
static void buspins(int bus, int family, int set) {
  int pins[3];
  if (family == 2) {
    pins[0] = cfg.spi[bus].sck;
    pins[1] = cfg.spi[bus].mosi;
    pins[2] = cfg.spi[bus].miso;
  } else {
    pins[0] = cfg.i2c[bus].sda;
    pins[1] = cfg.i2c[bus].scl;
    pins[2] = -1;
  }
  for (int j = 0; j < 3; j++)
    if (pins[j] >= 0)
      owner[pins[j]] = set ? family * 10 + bus : 0;
}
static int buscheck(int bus, int family) {
  int pins[3];
  if (family == 2) {
    pins[0] = cfg.spi[bus].sck;
    pins[1] = cfg.spi[bus].mosi;
    pins[2] = cfg.spi[bus].miso;
  } else {
    pins[0] = cfg.i2c[bus].sda;
    pins[1] = cfg.i2c[bus].scl;
    pins[2] = -1;
  }
  if (pins[0] < 0 || pins[1] < 0)
    return HX_UNSUPPORTED;
  for (int j = 0; j < 3; j++) {
    int r = claim(pins[j], family * 10 + bus);
    if (r < 0)
      return r;
  }
  return 0;
}
int32_t hex_spi_info(int32_t bus,int32_t field){
 if(!ready)return HX_HANDLE;
#if defined(NILFRAMEWORK_BOARD_BUS_MAP)
 bus=hex_board_spi_slot(bus);
#endif
 if(bus<0 || bus>=HX_BUSES || field<0 || field>1)return HX_ARGUMENT;
 return hx_spi_info(&cfg,bus,field);
}
int hex_port_init(const HxPortConfig *c) {
  if (ready || live())
    return HX_BUSY;
  if (!c || c->pin_count < 1 || c->pin_count > HX_PINS || !c->timeout_ms ||
      c->timeout_ms > 60000)
    return HX_ARGUMENT;
  /* Every enabled signal is validated before copying or SDK mutation. */
  for (int b = 0; b < HX_BUSES; b++) {
    int p[5] = {c->spi[b].sck, c->spi[b].mosi, c->spi[b].miso, c->i2c[b].sda,
                c->i2c[b].scl};
    if ((p[0] < 0) != (p[1] < 0) || (p[3] < 0) != (p[4] < 0) ||
        (p[0] < 0 && p[2] >= 0))
      return HX_ARGUMENT;
    for (int j = 0; j < 5; j++)
      if (p[j] >= 0) {
        if (p[j] >= c->pin_count ||
            !(c->allowed[p[j] / 32] & (UINT32_C(1) << (p[j] % 32))))
          return HX_ARGUMENT;
        for (int k = 0; k < j; k++)
          if (p[k] == p[j])
            return HX_ARGUMENT;
        for (int a = 0; a < b; a++) {
          int q[5] = {c->spi[a].sck, c->spi[a].mosi, c->spi[a].miso,
                      c->i2c[a].sda, c->i2c[a].scl};
          for (int k = 0; k < 5; k++)
            if (p[j] == q[k])
              return HX_ARGUMENT;
        }
      }
    if (p[3] >= 0 && (c->i2c[b].speed < 0 || c->i2c[b].speed > 2))
      return HX_ARGUMENT;
#if defined(NILFRAMEWORK_STM32)
    if (p[0] >= 0 && (!c->spi[b].instance || !c->spi[b].peripheral_hz))
      return HX_ARGUMENT;
    if (p[3] >= 0 && !c->i2c[b].instance)
      return HX_ARGUMENT;
    for (int a = 0; a < b; a++) {
      if (p[0] >= 0 && c->spi[a].sck >= 0 &&
          c->spi[a].instance == c->spi[b].instance)
        return HX_ARGUMENT;
      if (p[3] >= 0 && c->i2c[a].sda >= 0 &&
          c->i2c[a].instance == c->i2c[b].instance)
        return HX_ARGUMENT;
    }
#endif
  }
  if(analog_epoch==INT_MAX)return HX_LIMIT;
  cfg = *c;
  analog_epoch++;
#if defined(NILFRAMEWORK_ESP32)
  uart_router=analog_router=0;
#endif
  ready = 1;
  return 0;
}
int hex_port_deinit(void) {
  if (live() || any_async())
    return HX_BUSY;
  if (ready) {
    int e = hx_port_cleanup();
    if (e < 0)
      return e;
  }
  for (int p = 0; p < HX_PINS; p++)
    owner[p] = 0;
  uintptr_t lock = hx_irq_lock(0);
  edge_read = edge_write = edge_count = 0;
  dropped = 0;
  hx_irq_unlock(lock, 0);
  ready = 0;
  return 0;
}
int32_t hex_gpio_count(void) { return ready ? cfg.pin_count : HX_ARGUMENT; }
int hex_devices_epoch(void){return ready?analog_epoch:HX_ARGUMENT;}
int hex_devices_pin_allowed(int p){return allowed(p);}
int hex_devices_pin_busy(int p){return !allowed(p)?HX_ARGUMENT:owner[p]!=0;}
int hex_devices_borrow_gpio_input(int p){if(!allowed(p))return HX_ARGUMENT;if(owner[p]!=1 || modes[p]>2 || irq_events[p])return HX_BUSY;owner[p]=203;return 0;}
int hex_devices_release_gpio_input(int p){if(!allowed(p))return HX_ARGUMENT;if(owner[p]!=203)return HX_HANDLE;owner[p]=1;return 0;}
#if defined(NILFRAMEWORK_ESP32)
int hex_port_i2c_slave_claim(int bus,int *slot,int *sda,int *scl){
 if(!ready || !slot || !sda || !scl)return HX_ARGUMENT;
#if defined(NILFRAMEWORK_BOARD_BUS_MAP)
 bus=hex_board_i2c_slot(bus);
#endif
 if(bus<0 || bus>=HX_BUSES)return HX_ARGUMENT;
 if(slave_held[bus] || refs(i2c,bus) || busy[1][bus])return HX_BUSY;
 int e=buscheck(bus,3);if(e<0)return e;
 *slot=bus;*sda=cfg.i2c[bus].sda;*scl=cfg.i2c[bus].scl;
 buspins(bus,3,1);slave_held[bus]=1;return 0;
}
void hex_port_i2c_slave_release(int slot){if(slot>=0 && slot<HX_BUSES && slave_held[slot]){buspins(slot,3,0);slave_held[slot]=0;}}
/* Explicit NF function IDs; bus numbers follow the same public-ID translation
 * as open(), including optional board maps. This only edits inactive routes.
 * The SDK applies pins on subsequent open, never while a device owns them. */
static int *function_pin(int f, int *bus, int *family) {
  int kind=(unsigned)f>>16,b=((unsigned)f>>8)&255,signal=f&255;
  *family=kind;*bus=b;
  if(kind!=1 && kind!=2)return NULL;
#if defined(NILFRAMEWORK_BOARD_BUS_MAP)
  b=kind==1?hex_board_spi_slot(b):hex_board_i2c_slot(b);
#endif
  *bus=b;
  if(b<0 || b>=HX_BUSES)return NULL;
  if(kind==1)return signal==0?&cfg.spi[b].mosi:signal==1?&cfg.spi[b].miso:signal==2?&cfg.spi[b].sck:NULL;
  return signal==0?&cfg.i2c[b].sda:signal==1?&cfg.i2c[b].scl:NULL;
}
int32_t hex_esp32_bus_function(int32_t function,int32_t pin,int32_t write) {
  if(!ready)return HX_HANDLE;
  int bus,family;int *target=function_pin(function,&bus,&family);
  if(!target)return HX_UNSUPPORTED;
  if(!write)return *target;
  if(write!=1 || !allowed(pin))return HX_ARGUMENT;
  if(live() || any_async())return HX_BUSY;
  /* Do not create duplicate SPI/I2C signal assignments, even before opening. */
  for(int b=0;b<HX_BUSES;b++) {
    int *signals[]={&cfg.spi[b].sck,&cfg.spi[b].mosi,&cfg.spi[b].miso,&cfg.i2c[b].sda,&cfg.i2c[b].scl};
    for(int i=0;i<5;i++)if(signals[i]!=target && *signals[i]==pin)return HX_BUSY;
  }
  if(hx_gpio_supported(&cfg,pin,family==1 && (function&255)==1?0:3)!=1)return HX_ARGUMENT;
  *target=pin;return 0;
}
#endif
int hex_devices_claim_analog(int p){if(!allowed(p))return HX_ARGUMENT;if(owner[p])return HX_BUSY;owner[p]=200;return 0;}
void hex_devices_release_analog(int p){if(p>=0&&p<HX_PINS&&owner[p]==200)owner[p]=0;}
int hex_devices_claim_dac(int p){if(!allowed(p))return HX_ARGUMENT;if(owner[p])return HX_BUSY;owner[p]=202;return 0;}
void hex_devices_release_dac(int p){if(p>=0&&p<HX_PINS&&owner[p]==202)owner[p]=0;}
int hex_devices_claim_uart(int p){if(!allowed(p))return HX_ARGUMENT;if(owner[p])return HX_BUSY;owner[p]=201;return 0;}
void hex_devices_release_uart(int p){if(p>=0&&p<HX_PINS&&owner[p]==201)owner[p]=0;}
void *hex_devices_gpio_port(int p){return allowed(p)?cfg.ports[p/16]:NULL;}
int32_t hex_gpio_supported(int32_t p, int32_t m) {
  return allowed(p) ? hx_gpio_supported(&cfg, p, m) : 0;
}
int32_t hex_gpio_open(int32_t p, int32_t m) {
  if (!allowed(p) || !hx_gpio_supported(&cfg, p, m))
    return HX_ARGUMENT;
  if (owner[p])
    return HX_BUSY;
  if (irq_events[p])
    return HX_BUSY;
  int r = hx_gpio_mode(&cfg, p, m);
  if (r < 0)
    return r;
  owner[p] = 1;
  modes[p] = m;
  return 0;
}
int32_t hex_gpio_close(int32_t p) {
  if (!allowed(p) || owner[p] != 1)
    return HX_HANDLE;
  int disabled = hex_gpio_irq_configure(p, 0);
  if (disabled < 0)
    return disabled;
  int r = hx_gpio_close(&cfg, p);
  if (r >= 0)
    owner[p] = 0;
  return r;
}
int32_t hex_gpio_mode(int32_t p, int32_t m) {
  if (!allowed(p) || owner[p] != 1)
    return HX_HANDLE;
  if (!hx_gpio_supported(&cfg, p, m))
    return HX_UNSUPPORTED;
  if (irq_events[p])
    return HX_BUSY;
  int r = hx_gpio_mode(&cfg, p, m);
  if (r >= 0)
    modes[p] = m;
  return r;
}
int32_t hex_gpio_read(int32_t p) {
  return allowed(p) && (owner[p] == 1 || owner[p] == 203) ? hx_gpio_read(&cfg, p) : HX_HANDLE;
}
int32_t hex_gpio_write(int32_t p, int32_t v) {
  if (!allowed(p) || owner[p] != 1)
    return HX_HANDLE;
  if (modes[p] < 3 || (v != 0 && v != 1))
    return HX_ARGUMENT;
  return hx_gpio_write(&cfg, p, v);
}
static Device *lookup(Device *d, int h) {
  if (h <= 0)
    return NULL;
  for (int j = 0; j < HX_DEVICES; j++)
    if (d[j].handle == h)
      return &d[j];
  return NULL;
}
static Device *slot(Device *d) {
  for (int j = 0; j < HX_DEVICES; j++)
    if (!d[j].handle)
      return &d[j];
  return NULL;
}
int32_t hex_spi_open(int32_t b, int32_t cs, int32_t clock, int32_t mode,
                     int32_t flow, int32_t bits, int32_t active,
                     int32_t configuration) {
#if defined(NILFRAMEWORK_BOARD_BUS_MAP)
  b=hex_board_spi_slot(b);
#endif
  if (!ready || b < 0 || b >= HX_BUSES || cs < -1 || clock <= 0 || mode < 0 ||
      mode > 3 || flow < 0 || flow > 1 || (bits != 8 && bits != 16) ||
      active < 0 || active > 1 || configuration < 0 || configuration > 2)
    return HX_ARGUMENT;
  for (int j = 0; j < HX_DEVICES; j++)
    if (spi[j].handle && spi[j].bus == b && spi[j].cs == cs)
      return HX_SPI_DUPLICATE;
  if (busy[0][b])
    return HX_BUSY;
  int r = buscheck(b, 2);
  if (r < 0)
    return r;
  if (cs >= 0 && (!allowed(cs) || owner[cs]))
    return HX_BUSY;
  int pins[3] = {cfg.spi[b].sck, cfg.spi[b].mosi, cfg.spi[b].miso};
  for (int j = 0; j < 3; j++)
    if (cs >= 0 && cs == pins[j])
      return HX_ARGUMENT;
  for (int j = 0; j < HX_DEVICES; j++)
    if (spi[j].handle && spi[j].bus == b) {
      if (cs < 0 || spi[j].cs < 0)
        return HX_BUSY;
#if defined(NILFRAMEWORK_STM32)
      if (spi[j].clock != clock || spi[j].mode != mode || spi[j].flow != flow ||
          spi[j].bits != bits)
        return HX_BUSY;
#endif
    }
  Device *d = slot(spi);
  if (!d || serial == INT_MAX)
    return HX_LIMIT;
  void *native = NULL;
  r = hx_spi_open(&cfg, b, cs, clock, mode, flow, bits, active, &native);
  if (r < 0) {
    if (r == HX_CLEANUP)
      buspins(b, 2, 1);
    return r;
  }
  *d = (Device){.handle = ++serial,
                .bus = b,
                .cs = cs,
                .bits = bits,
                .configuration = configuration,
                .native = native,
                .clock = clock,
                .mode = mode,
                .flow = flow,
                .active = active};
  buspins(b, 2, 1);
  if (cs >= 0)
    owner[cs] = 100;
  return d->handle;
}
int32_t hex_spi_close(int32_t h) {
  Device *d = lookup(spi, h);
  if (d && busy[0][d->bus])
    return HX_BUSY;
  if (!d)
    return HX_HANDLE;
  int r = hx_spi_close(&cfg, d->bus, d->native, refs(spi, d->bus) == 1);
  if (r < 0)
    return r;
  if (d->cs >= 0)
    owner[d->cs] = 0;
  if (refs(spi, d->bus) == 1)
    buspins(d->bus, 2, 0);
  d->handle = 0;
  return 0;
}
static int buffers(const void *w, int wo, int wc, void *r, int ro, int rc,
                   int op, int scale) {
  if (wo < 0 || ro < 0 || wc < 0 || rc < 0 || op < 0 || op > 2 ||
      wo > INT_MAX / scale - wc || ro > INT_MAX / scale - rc || (!w && wc) ||
      (!r && rc))
    return 0;
  if ((op == 0 && rc) || (op == 1 && wc) || (op == 2 && wc != rc))
    return 0;
  return 1;
}
int32_t hex_spi_transfer(int32_t h, const void *w, int32_t wo, int32_t wc,
                         void *r, int32_t ro, int32_t rc, int32_t op,
                         int32_t bits) {
  Device *d = lookup(spi, h);
  if (d && busy[0][d->bus])
    return HX_BUSY;
  if (!d)
    return HX_HANDLE;
  if ((bits != 8 && bits != 16) || bits != d->bits ||
      !buffers(w, wo, wc, r, ro, rc, op, bits / 8))
    return HX_ARGUMENT;
  if ((op == 2 && d->configuration != 0) ||
      (op != 0 && (d->configuration == 2 || cfg.spi[d->bus].miso < 0)))
    return HX_UNSUPPORTED;
  int n = op == 1 ? rc : wc;
  if (!n)
    return 0;
  return hx_spi_transfer(
      &cfg, d->native, wc ? (const uint8_t *)w + wo * (bits / 8) : NULL,
      rc ? (uint8_t *)r + ro * (bits / 8) : NULL, n, op, bits);
}
int32_t hex_i2c_open(int32_t b, int32_t address, int32_t speed) {
#if defined(NILFRAMEWORK_BOARD_BUS_MAP)
  b=hex_board_i2c_slot(b);
#endif
  if (!ready || b < 0 || b >= HX_BUSES || address < 8 || address > 119 ||
      speed < 0 || speed > 2)
    return HX_ARGUMENT;
#if defined(NILFRAMEWORK_ESP32)
  if(slave_held[b])return HX_BUSY;
#endif
  if (speed != cfg.i2c[b].speed)
    return HX_UNSUPPORTED;
  if (busy[1][b])
    return HX_BUSY;
  int r = buscheck(b, 3);
  if (r < 0)
    return r;
  for (int j = 0; j < HX_DEVICES; j++)
    if (i2c[j].handle && i2c[j].bus == b && i2c[j].address == address)
      return HX_BUSY;
  Device *d = slot(i2c);
  if (!d || serial == INT_MAX)
    return HX_LIMIT;
  void *native = NULL;
  r = hx_i2c_open(&cfg, b, address, speed, &native);
  if (r < 0) {
    if (r == HX_CLEANUP)
      buspins(b, 3, 1);
    return r;
  }
  *d = (Device){
      .handle = ++serial, .bus = b, .address = address, .native = native};
  buspins(b, 3, 1);
  return d->handle;
}
int32_t hex_i2c_close(int32_t h) {
  Device *d = lookup(i2c, h);
  if (d && busy[1][d->bus])
    return HX_BUSY;
  if (!d)
    return HX_HANDLE;
  int r = hx_i2c_close(&cfg, d->bus, d->native, refs(i2c, d->bus) == 1);
  if (r < 0)
    return r;
  if (refs(i2c, d->bus) == 1)
    buspins(d->bus, 3, 0);
  d->handle = 0;
  return 0;
}
int32_t hex_i2c_transfer(int32_t h, const uint8_t *w, int32_t wo, int32_t wc,
                         uint8_t *r, int32_t ro, int32_t rc, int32_t op,
                         int32_t *count) {
  if (!count)
    return HX_ARGUMENT;
  *count = 0;
  Device *d = lookup(i2c, h);
  if (d && busy[1][d->bus])
    return HX_BUSY;
  if (!d)
    return HX_HANDLE;
  /* I2C WriteRead permits unequal lengths. */
  if (wo < 0 || ro < 0 || wc < 0 || rc < 0 || wo > INT_MAX - wc ||
      ro > INT_MAX - rc || wc > INT_MAX - rc || (!w && wc) || (!r && rc) ||
      op < 0 || op > 2 || (op == 0 && rc) || (op == 1 && wc))
    return HX_ARGUMENT;
  if (!wc && !rc)
    return 1;
  int completed = 0;
  int result = hx_i2c_transfer(&cfg, d->native, d->address, w ? w + wo : NULL,
                               wc, r ? r + ro : NULL, rc, op, &completed);
  *count = completed;
  return result;
}
#include "port_async.inc"
