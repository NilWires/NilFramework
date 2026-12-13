typedef struct {
  int used, kind, address, wc, rc, op, bits, phase, cancelling, failure;
  void *native;
  const HxPortConfig *config;
  _Alignas(32) uint8_t tx[512], rx[512];
} SdkAsync;
#if defined(NILFRAMEWORK_STM32_H7)
/* BSP must route this zero-initialized section to DMA1/2-accessible SRAM.
   DTCM is not DMA memory. Bounds are exclusive board-owned linker limits. */
static SdkAsync async_slots[4] __attribute__((section(".bss.nilframework_dma")));
static int dma_memory_ok(const SdkAsync *a) {
#if defined(NILFRAMEWORK_STM32_DMA_BEGIN) && defined(NILFRAMEWORK_STM32_DMA_END)
  return (uintptr_t)a >= (uintptr_t)NILFRAMEWORK_STM32_DMA_BEGIN &&
         (uintptr_t)a + sizeof(*a) <= (uintptr_t)NILFRAMEWORK_STM32_DMA_END;
#else
  (void)a;
  return 0;
#endif
}
static void dma_prepare(SdkAsync *a) {
  SCB_CleanDCache_by_Addr((uint32_t *)a->tx, sizeof(a->tx));
  SCB_CleanInvalidateDCache_by_Addr((uint32_t *)a->rx, sizeof(a->rx));
  __DSB();
}
static void dma_complete(SdkAsync *a) {
  SCB_InvalidateDCache_by_Addr((uint32_t *)a->rx, sizeof(a->rx));
  __DSB();
}
#else
static SdkAsync async_slots[4];
static int dma_memory_ok(const SdkAsync *a) { (void)a; return 1; }
static void dma_prepare(SdkAsync *a) { (void)a; }
static void dma_complete(SdkAsync *a) { (void)a; }
#endif
static int dma_off(DMA_HandleTypeDef *h) {
#if defined(NILFRAMEWORK_STM32_G0)||defined(NILFRAMEWORK_STM32_G4)
  if (!h || !h->Instance) return 1;
  /* Unlike stream DMA, normal channel DMA can retain EN after CNDTR reaches
   * zero. Wait for HAL completion before explicitly disabling the idle channel.
   * EN alone is neither completion evidence nor proof that DMA is still active. */
  if ((h->Instance->CCR & DMA_CCR_EN) && h->Init.Mode == DMA_NORMAL &&
      h->State == HAL_DMA_STATE_READY && h->Instance->CNDTR == 0) {
    __HAL_DMA_DISABLE(h);
    __DSB();
  }
  return !(h->Instance->CCR & DMA_CCR_EN);
#elif defined(NILFRAMEWORK_STM32_H7)
  return !h||!h->Instance||!(((DMA_Stream_TypeDef*)h->Instance)->CR&DMA_SxCR_EN);
#else
  return !h || !h->Instance || !(h->Instance->CR & DMA_SxCR_EN);
#endif
}
static int dma_valid(DMA_HandleTypeDef*h){
#if defined(NILFRAMEWORK_STM32_H7)
 return h&&IS_DMA_STREAM_INSTANCE(h->Instance);
#else
 return h&&h->Instance;
#endif
}
static int dma_ready(DMA_HandleTypeDef *h, int bits, int direction) {
  uint32_t width = bits == 16 ? DMA_MDATAALIGN_HALFWORD : DMA_MDATAALIGN_BYTE;
  uint32_t peripheral =
      bits == 16 ? DMA_PDATAALIGN_HALFWORD : DMA_PDATAALIGN_BYTE;
  return dma_valid(h) && h->Init.Direction == (uint32_t)direction &&
         h->Init.MemDataAlignment == width &&
         h->Init.PeriphDataAlignment == peripheral &&
         h->Init.MemInc == DMA_MINC_ENABLE &&
         h->Init.PeriphInc == DMA_PINC_DISABLE && h->Init.Mode == DMA_NORMAL;
}
static int i2c_bus(const HxPortConfig *c, const I2C_HandleTypeDef *h) {
  for (int b = 0; b < HX_BUSES; b++)
    if (c->i2c[b].instance == h)
      return b;
  return -1;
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
  if (!dma_memory_ok(a))
    return HX_UNSUPPORTED;
  if (kind) {
    I2C_HandleTypeDef *h = native;
    int bus = i2c_bus(c, h);
    if (bus < 0 || i2c_fault[bus])
      return HX_IO;
    if ((wc && !dma_ready(h->hdmatx, 8, DMA_MEMORY_TO_PERIPH)) ||
        (rc && !dma_ready(h->hdmarx, 8, DMA_PERIPH_TO_MEMORY)))
      return HX_UNSUPPORTED;
  } else {
    Spi *s = native;
    if (!dma_ready(s->handle->hdmatx, bits, DMA_MEMORY_TO_PERIPH) ||
        (op && !dma_ready(s->handle->hdmarx, bits, DMA_PERIPH_TO_MEMORY)))
      return HX_UNSUPPORTED;
  }
  a->used = 1;
  a->kind = kind;
  a->address = address;
  a->wc = wc;
  a->rc = rc;
  a->op = op;
  a->bits = bits;
  a->native = native;
  (void)r;
  a->config = c;
  a->phase = 0;
  a->cancelling = 0;
  a->failure = 0;
  const uint8_t *src = w;
  int bytes = (op == 1 ? rc : wc) * (bits / 8);
  for (int j = 0; j < (kind ? wc : bytes); j++)
    a->tx[j] = src ? src[j] : 0;
  dma_prepare(a);
  HAL_StatusTypeDef e;
  if (kind) {
    I2C_HandleTypeDef *h = native;
    if (wc && rc) {
      a->phase = 1;
      e = HAL_I2C_Master_Seq_Transmit_DMA(h, (uint16_t)(address << 1), a->tx,
                                          (uint16_t)wc, I2C_FIRST_FRAME);
    } else if (wc)
      e = HAL_I2C_Master_Transmit_DMA(h, (uint16_t)(address << 1), a->tx,
                                      (uint16_t)wc);
    else
      e = HAL_I2C_Master_Receive_DMA(h, (uint16_t)(address << 1), a->rx,
                                     (uint16_t)rc);
  } else {
    Spi *s = native;
    if (s->cs >= 0)
      hx_gpio_write(c, s->cs, s->active);
    if (op == 0)
      e = HAL_SPI_Transmit_DMA(s->handle, a->tx, (uint16_t)wc);
    else
      e = HAL_SPI_TransmitReceive_DMA(s->handle, a->tx, a->rx,
                                      (uint16_t)(op == 1 ? rc : wc));
  }
  if (e != HAL_OK) {
    /* A multi-stream start may fail after one stream was enabled. Never reuse
       staging until abort and quiescence are confirmed, even on start failure.
     */
    a->failure = error(e);
    hx_async_cancel(a);
    *out = a;
    return 0;
  }
  *out = a;
  return 0;
}
int hx_async_cancel(void *native) {
  SdkAsync *a = native;
  if (!a->used)
    return HX_HANDLE;
  a->cancelling = 1;
  if (a->kind) {
    I2C_HandleTypeDef *h = a->native;
    /* Deinit disables I2C requests/IRQ via MSP; DMA is independently aborted.
       Keep the slot until both stream EN bits are confirmed clear. */
    HAL_I2C_DeInit(h);
    if (h->hdmatx && !dma_off(h->hdmatx))
      HAL_DMA_Abort(h->hdmatx);
    if (h->hdmarx && !dma_off(h->hdmarx))
      HAL_DMA_Abort(h->hdmarx);
  } else {
    Spi *s = a->native;
    HAL_SPI_Abort(s->handle);
  }
  return 0;
}
int hx_async_poll(void *native, int *result, int *count) {
  SdkAsync *a = native;
  if (!a->used)
    return HX_HANDLE;
  if (a->kind) {
    I2C_HandleTypeDef *h = a->native;
    if (!dma_off(h->hdmatx) || !dma_off(h->hdmarx))
      return 0;
    if (a->cancelling) {
      /* Both DMA streams are confirmed off, so staging and caller buffers are
         no longer reachable by hardware. A bus that cannot be restored must
         not keep the operation nonterminal: finish it and quarantine the bus
         (as the blocking path does) until the last device closes it. */
      if (restore_i2c(a->config,h) < 0) {
        int bus = i2c_bus(a->config, h);
        if (bus >= 0)
          i2c_fault[bus] = 1;
        if (!a->failure)
          a->failure = HX_IO;
      }
      *result = a->failure ? a->failure : -10;
      *count = 0;
    } else {
      if (HAL_I2C_GetState(h) != HAL_I2C_STATE_READY)
        return 0;
      uint32_t err = HAL_I2C_GetError(h);
      if (err) {
        *result = (err & HAL_I2C_ERROR_AF) ? 4 : 0;
        *count = 0;
      } else if (a->phase == 1) {
        HAL_StatusTypeDef e = HAL_I2C_Master_Seq_Receive_DMA(
            h, (uint16_t)(a->address << 1), a->rx, (uint16_t)a->rc,
            I2C_LAST_FRAME);
        if (e != HAL_OK) {
          a->failure = error(e);
          hx_async_cancel(a);
          return 0;
        }
        a->phase = 2;
        return 0;
      } else {
        *result = 1;
        *count = a->wc + a->rc;
      }
    }
  } else {
    Spi *s = a->native;
    SPI_HandleTypeDef *h = s->handle;
    if (!dma_off(h->hdmatx) || !dma_off(h->hdmarx) ||
        HAL_SPI_GetState(h) != HAL_SPI_STATE_READY)
      return 0;
    *result = a->failure            ? a->failure
              : a->cancelling       ? -10
              : HAL_SPI_GetError(h) ? HX_IO
                                    : 0;
    *count = *result ? 0 : a->op == 1 ? a->rc : a->wc;
    if (s->cs >= 0)
      hx_gpio_write(a->config, s->cs, !s->active);
  }
  /* Called only after streams are disabled and the peripheral is quiescent.
     Invalidating earlier could race an in-flight DMA/cache line fill. */
  dma_complete(a);
  a->used = 0;
  return 1;
}

void hx_async_read(void *native, void *read, int bytes) {
  SdkAsync *a = native;
  uint8_t *dst = read;
  for (int j = 0; j < bytes; j++)
    dst[j] = a->rx[j];
}
