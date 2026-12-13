/* SPI is queued to IDF DMA. ESP32 I2C has no DMA engine: a bounded driver call
   runs on a worker task. Worker touches staging only, never managed objects. */
typedef struct {
  int used, kind, wc, rc, op, bits, result, count, address;
  int done;
  const HxPortConfig *config;
  void *native;
  spi_transaction_t transaction;
  _Alignas(16) uint8_t tx[512], rx[512];
} SdkAsync;
static SdkAsync async_slots[4];
static void i2c_worker(void *arg) {
  SdkAsync *a = arg;
  a->result =
      hx_i2c_transfer(a->config, a->native, a->address, a->wc ? a->tx : NULL,
                      a->wc, a->rc ? a->rx : NULL, a->rc, a->op, &a->count);
  /* No access to a after publication: poll may immediately reuse this slot. */
  uintptr_t lock = hx_irq_lock(0);
  a->done = 1;
  hx_irq_unlock(lock, 0);
  vTaskDelete(NULL);
}
int hx_async_start(const HxPortConfig *c, void *native, int kind, int address,
                   const void *w, int wc, void *r, int rc, int op, int bits,
                   void **out) {
  SdkAsync *a = NULL;
  for (int j = 0; j < 4; j++)
    if (!async_slots[j].used) {
      a = &async_slots[j];
      break;
    }
  if (!a)
    return HX_LIMIT;
  a->used = 1;
  a->kind = kind;
  a->native = native;
  a->config = c;
  a->address = address;
  a->wc = wc;
  a->rc = rc;
  a->op = op;
  a->bits = bits;
  (void)r;
  a->count = 0;
  a->result = 0;
  a->done = 0;
  Spi *s = kind ? NULL : native;
  if (s && s->removed) {
    a->used = 0;
    return HX_HANDLE;
  }
  const uint8_t *src = w;
  int bytes = (op == 1 ? rc : wc) * (bits / 8);
  for (int j = 0; j < (kind ? wc : bytes); j++)
    a->tx[j] = src ? src[!kind && bits == 16 && !s->flow ? (j ^ 1) : j] : 0;
  if (kind) {
    /* task allocation failure is explicit, not a synchronous successful
     * fallback */
    if (xTaskCreate(i2c_worker, "ha-i2c", 3072, a, uxTaskPriorityGet(NULL),
                    NULL) != pdPASS) {
      a->used = 0;
      return HX_LIMIT;
    }
  } else {
    a->transaction = (spi_transaction_t){.length = (size_t)bytes * 8,
                                         .rxlength = op ? (size_t)bytes * 8 : 0,
                                         .tx_buffer = a->tx,
                                         .rx_buffer = op ? a->rx : NULL};
    esp_err_t e = spi_device_queue_trans(s->handle, &a->transaction, 0);
    if (e != ESP_OK) {
      a->used = 0;
      return error(e);
    }
  }
  *out = a;
  return 0;
}
int hx_async_poll(void *native, int *result, int *count) {
  SdkAsync *a = native;
  if (!a->used)
    return HX_HANDLE;
  if (a->kind) {
    uintptr_t lock = hx_irq_lock(0);
    int done = a->done;
    hx_irq_unlock(lock, 0);
    if (!done) {
      taskYIELD();
      return 0;
    }
    *result = a->result;
    *count = a->count;
  } else {
    Spi *s = a->native;
    spi_transaction_t *completed = NULL;
    esp_err_t e = spi_device_get_trans_result(s->handle, &completed, 0);
    if (e == ESP_ERR_TIMEOUT)
      return 0;
    if (e != ESP_OK)
      return error(e);
    if (completed != &a->transaction)
      return HX_IO;
    *result = 0;
    *count = a->op == 1 ? a->rc : a->wc;
  }
  a->used = 0;
  return 1;
}
int hx_async_cancel(void *native) {
  SdkAsync *a = native;
  return a->used ? 0 : HX_HANDLE;
}

void hx_async_read(void *native, void *read, int bytes) {
  SdkAsync *a = native;
  uint8_t *dst = read;
  Spi *s = a->kind ? NULL : a->native;
  for (int j = 0; j < bytes; j++)
    dst[!a->kind && a->bits == 16 && !s->flow ? (j ^ 1) : j] = a->rx[j];
}
