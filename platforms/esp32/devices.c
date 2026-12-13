/* ESP-IDF 5.5 new master I2C driver. Serialized application-task calls only. */
#include "nilframework_port.h"
#if !defined(NILFRAMEWORK_ESP32)
#error ESP32 backend selected for another platform
#endif
#include "driver/gpio.h"
#include "driver/i2c_master.h"
#include "driver/spi_master.h"
#include "esp_clk_tree.h"
#include "hal/spi_hal.h"
#include "esp_rom_sys.h"
#include "esp_timer.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
int hx_spi_info(const HxPortConfig *c,int bus,int field){
 (void)c;
 if(bus+1>=SPI_HOST_MAX)return HX_UNSUPPORTED;
 uint32_t source=0;
 if(esp_clk_tree_src_get_freq_hz((soc_module_clk_t)SPI_CLK_SRC_DEFAULT,ESP_CLK_TREE_SRC_FREQ_PRECISION_CACHED,&source)!=ESP_OK || !source || source>INT32_MAX)return HX_IO;
 /* Pure HAL calculation uses this SoC's divider widths, without opening or
    mutating a controller. Max is the source clock; Hz=1 finds the lowest divider. */
 int hz=spi_hal_master_cal_clock((int)source,field?(int)source:1,128);
 return hz>0?hz:HX_IO;
}
typedef struct {
  spi_device_handle_t handle;
  int bits, flow, removed;
} Spi;
static Spi devices[HX_DEVICES];
typedef struct {
  i2c_master_dev_handle_t handle;
  int removed;
} I2c;
static I2c i2c_devices[HX_DEVICES];
static int spi_refs[HX_BUSES], i2c_refs[HX_BUSES];
static int spi_initialized[HX_BUSES];
static i2c_master_bus_handle_t buses[HX_BUSES];
static int error(esp_err_t);
static portMUX_TYPE irq_mux = portMUX_INITIALIZER_UNLOCKED;
uintptr_t hx_irq_lock(int isr) {
  if (isr) {
    portENTER_CRITICAL_ISR(&irq_mux);
  } else {
    portENTER_CRITICAL(&irq_mux);
  }
  return 0;
}
void hx_irq_unlock(uintptr_t token, int isr) {
  (void)token;
  if (isr) {
    portEXIT_CRITICAL_ISR(&irq_mux);
  } else {
    portEXIT_CRITICAL(&irq_mux);
  }
}
static void gpio_edge(void *arg) {
  int pin = (int)(uintptr_t)arg;
  hex_port_gpio_edge(pin, gpio_get_level(pin));
}
static int irq_service;
int hx_gpio_irq(const HxPortConfig *c, int p, int events, int mode) {
  (void)c;
  (void)mode;
  if (!events) {
    esp_err_t e = gpio_intr_disable(p);
    if (e != ESP_OK)
      return error(e);
    if (irq_service) {
      e = gpio_isr_handler_remove(p);
      if (e != ESP_OK)
        return error(e);
    }
    return error(gpio_set_intr_type(p, GPIO_INTR_DISABLE));
  }
  if (!irq_service) {
    esp_err_t e = gpio_install_isr_service(0);
    if (e != ESP_OK && e != ESP_ERR_INVALID_STATE)
      return error(e);
    irq_service = 1;
  }
  esp_err_t e = gpio_intr_disable(p);
  if (e != ESP_OK)
    return error(e);
  e = gpio_isr_handler_add(p, gpio_edge, (void *)(uintptr_t)p);
  if (e != ESP_OK)
    return error(e);
  e = gpio_set_intr_type(p, events == 1   ? GPIO_INTR_POSEDGE
                            : events == 2 ? GPIO_INTR_NEGEDGE
                                          : GPIO_INTR_ANYEDGE);
  if (e != ESP_OK) {
    gpio_isr_handler_remove(p);
    return error(e);
  }
  return error(gpio_intr_enable(p));
}
static int error(esp_err_t e) {
  return e == ESP_OK ? 0 : e == ESP_ERR_TIMEOUT ? HX_TIMEOUT : HX_IO;
}
int hx_gpio_supported(const HxPortConfig *c, int p, int m) {
  (void)c;
  return GPIO_IS_VALID_GPIO(p) && m >= 0 && m <= 5 &&
         (m < 3 || GPIO_IS_VALID_OUTPUT_GPIO(p));
}
int hx_gpio_mode(const HxPortConfig *c, int p, int m) {
  (void)c;
  gpio_config_t v = {.pin_bit_mask = UINT64_C(1) << p,
                     .mode = m < 3    ? GPIO_MODE_INPUT
                             : m == 3 ? GPIO_MODE_INPUT_OUTPUT
                                      : GPIO_MODE_INPUT_OUTPUT_OD,
                     .pull_up_en = (m == 2 || m == 5) ? GPIO_PULLUP_ENABLE
                                                      : GPIO_PULLUP_DISABLE,
                     .pull_down_en =
                         m == 1 ? GPIO_PULLDOWN_ENABLE : GPIO_PULLDOWN_DISABLE,
                     .intr_type = GPIO_INTR_DISABLE};
  return error(gpio_config(&v));
}
int hx_gpio_close(const HxPortConfig *c, int p) {
  (void)c;
  return error(gpio_reset_pin(p));
}
int hx_gpio_read(const HxPortConfig *c, int p) {
  (void)c;
  return gpio_get_level(p);
}
int hx_gpio_write(const HxPortConfig *c, int p, int v) {
  (void)c;
  return error(gpio_set_level(p, v));
}
/* The largest write that is sent in one transaction without a copy on this side. */
#define HX_SPI_DIRECT_BYTES 4092
int hx_spi_open(const HxPortConfig *c, int b, int cs, int clock, int mode,
                int flow, int bits, int active, void **out) {
  Spi *s = NULL;
  for (int j = 0; j < HX_DEVICES; j++)
    if (!devices[j].handle) {
      s = &devices[j];
      break;
    }
  if (!s)
    return HX_LIMIT;
  /* Logical SPI0/1 map to user hosts SPI2/SPI3; never flash SPI1. */
  spi_host_device_t host = (spi_host_device_t)(b + 1);
  if (!spi_initialized[b]) {
    spi_bus_config_t v = {.sclk_io_num = c->spi[b].sck,
                          .mosi_io_num = c->spi[b].mosi,
                          .miso_io_num = c->spi[b].miso,
                          .quadwp_io_num = -1,
                          .quadhd_io_num = -1,
                          .data4_io_num = -1,
                          .data5_io_num = -1,
                          .data6_io_num = -1,
                          .data7_io_num = -1,
                          .max_transfer_sz = HX_SPI_DIRECT_BYTES};
    esp_err_t e = spi_bus_initialize(host, &v, SPI_DMA_CH_AUTO);
    if (e != ESP_OK)
      return error(e);
    spi_initialized[b] = 1;
  }
  spi_device_interface_config_t v = {.clock_speed_hz = clock,
                                     .mode = (uint8_t)mode,
                                     .spics_io_num = cs,
                                     .queue_size = 1,
                                     .flags =
                                         (flow ? SPI_DEVICE_BIT_LSBFIRST : 0) |
                                         (active ? SPI_DEVICE_POSITIVE_CS : 0)};
  esp_err_t e = spi_bus_add_device(host, &v, &s->handle);
  if (e != ESP_OK) {
    if (!spi_refs[b]) {
      if (spi_bus_free(host) != ESP_OK)
        return HX_CLEANUP;
      spi_initialized[b] = 0;
    }
    return error(e);
  }
  s->bits = bits;
  s->flow = flow;
  s->removed = 0;
  spi_refs[b]++;
  *out = s;
  return 0;
}
int hx_spi_close(const HxPortConfig *c, int b, void *native, int last) {
  (void)c;
  Spi *s = native;
  esp_err_t e;
  if (!s->removed) {
    e = spi_bus_remove_device(s->handle);
    if (e != ESP_OK)
      return error(e);
    s->removed = 1;
  }
  if (last) {
    e = spi_bus_free((spi_host_device_t)(b + 1));
    if (e != ESP_OK)
      return error(e);
    spi_initialized[b] = 0;
  }
  s->handle = NULL;
  spi_refs[b]--;
  return 0;
}
int hx_spi_transfer(const HxPortConfig *c, void *native, const void *w, void *r,
                    int n, int op, int bits) {
  (void)c;
  Spi *s = native;
  if (s->removed)
    return HX_HANDLE;
  int bytes = n * (bits / 8);
  const uint8_t *src = w;
  /* A write of bytes in wire order goes out from the caller's buffer, up to what one
     transaction of the driver carries; the driver copies it itself if DMA cannot read
     it in place. Everything else passes through the two buffers below. */
  if (op == 0 && !r && src && !(bits == 16 && !s->flow) && bytes > 512) {
    if (bytes > HX_SPI_DIRECT_BYTES)
      return HX_LIMIT;
    spi_transaction_t direct = {.length = (size_t)bytes * 8, .tx_buffer = src};
    return error(spi_device_transmit(s->handle, &direct));
  }
  if (bytes > 512)
    return HX_LIMIT;
  uint8_t tx[512], rx[512];
  for (int j = 0; j < bytes; j++)
    tx[j] = src ? src[bits == 16 && !s->flow ? (j ^ 1) : j] : 0;
  spi_transaction_t t = {.length = (size_t)bytes * 8,
                         .rxlength = op ? ((size_t)bytes * 8) : 0,
                         .tx_buffer = tx,
                         .rx_buffer = op ? rx : NULL};
  esp_err_t e = spi_device_transmit(s->handle, &t);
  if (e != ESP_OK)
    return error(e);
  if (r) {
    uint8_t *dst = r;
    for (int j = 0; j < bytes; j++)
      dst[bits == 16 && !s->flow ? (j ^ 1) : j] = rx[j];
  }
  return 0;
}
int hx_i2c_open(const HxPortConfig *c, int b, int address, int speed,
                void **out) {
  I2c *s = NULL;
  for (int j = 0; j < HX_DEVICES; j++)
    if (!i2c_devices[j].handle) {
      s = &i2c_devices[j];
      break;
    }
  if (!s)
    return HX_LIMIT;
  if (!buses[b]) {
    i2c_master_bus_config_t v = {.i2c_port = b,
                                 .sda_io_num = c->i2c[b].sda,
                                 .scl_io_num = c->i2c[b].scl,
                                 .clk_source = I2C_CLK_SRC_DEFAULT,
                                 .glitch_ignore_cnt = 7};
    esp_err_t e = i2c_new_master_bus(&v, &buses[b]);
    if (e != ESP_OK)
      return error(e);
  }
  i2c_device_config_t v = {.dev_addr_length = I2C_ADDR_BIT_LEN_7,
                           .device_address = (uint16_t)address,
                           .scl_speed_hz = speed == 0   ? 100000
                                           : speed == 1 ? 400000
                                                        : 1000000};
  i2c_master_dev_handle_t dev = NULL;
  esp_err_t e = i2c_master_bus_add_device(buses[b], &v, &dev);
  if (e != ESP_OK) {
    if (!i2c_refs[b]) {
      if (i2c_del_master_bus(buses[b]) != ESP_OK)
        return HX_CLEANUP;
      buses[b] = NULL;
    }
    return error(e);
  }
  s->handle = dev;
  s->removed = 0;
  i2c_refs[b]++;
  *out = s;
  return 0;
}
int hx_i2c_close(const HxPortConfig *c, int b, void *native, int last) {
  (void)c;
  I2c *s = native;
  esp_err_t e;
  if (!s->removed) {
    e = i2c_master_bus_rm_device(s->handle);
    if (e != ESP_OK)
      return error(e);
    s->removed = 1;
  }
  if (last) {
    e = i2c_del_master_bus(buses[b]);
    if (e != ESP_OK)
      return error(e);
    buses[b] = NULL;
  }
  s->handle = NULL;
  i2c_refs[b]--;
  return 0;
}
int hx_i2c_transfer(const HxPortConfig *c, void *native, int address,
                    const uint8_t *w, int wc, uint8_t *r, int rc, int op,
                    int *count) {
  (void)address;
  (void)op;
  esp_err_t e;
  I2c *s = native;
  if (s->removed)
    return HX_HANDLE;
  if (wc && rc)
    e = i2c_master_transmit_receive(s->handle, w, (size_t)wc, r, (size_t)rc,
                                    (int)c->timeout_ms);
  else if (wc)
    e = i2c_master_transmit(s->handle, w, (size_t)wc, (int)c->timeout_ms);
  else
    e = i2c_master_receive(s->handle, r, (size_t)rc, (int)c->timeout_ms);
  /* IDF does not expose reliable completed-byte counts on errors. */
  *count = e == ESP_OK ? wc + rc : 0;
  return e == ESP_OK                     ? 1
         : e == ESP_ERR_TIMEOUT          ? 2
         : e == ESP_ERR_INVALID_RESPONSE ? 4
                                         : 0;
}
int64_t hex_clock_ticks(void) { return esp_timer_get_time() * 10; }
int32_t hex_thread_sleep_ms(int32_t milliseconds) {
  if (milliseconds < 0 || xPortInIsrContext()) return HX_ARGUMENT;
  if (!milliseconds) { taskYIELD(); return 0; }
  int64_t deadline = esp_timer_get_time() + (int64_t)milliseconds * 1000;
  for (;;) {
    int64_t remaining = deadline - esp_timer_get_time();
    if (remaining <= 0) return 0;
    /* Bound the RTOS tick conversion, and recheck elapsed time because a
       tick-based wait can begin immediately before the next tick boundary. */
    uint32_t ticks = remaining >= 1000000 ? configTICK_RATE_HZ :
        (uint32_t)((remaining * configTICK_RATE_HZ + 999999) / 1000000);
    vTaskDelay(ticks ? ticks : 1);
  }
}
int32_t hex_delay_microseconds(int32_t us, int32_t yield) {
  (void)yield;
  if (us < 0)
    return HX_ARGUMENT;
  esp_rom_delay_us((uint32_t)us);
  return 0;
}
int hx_port_cleanup(void) {
  for (int b = 0; b < HX_BUSES; b++) {
    if (spi_initialized[b]) {
      int e = error(spi_bus_free((spi_host_device_t)(b + 1)));
      if (e < 0)
        return e;
      spi_initialized[b] = 0;
    }
    if (buses[b]) {
      int e = error(i2c_del_master_bus(buses[b]));
      if (e < 0)
        return e;
      buses[b] = NULL;
    }
  }
  return 0;
}
#include "async.inc"
