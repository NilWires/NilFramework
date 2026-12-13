static void (*gpio_handlers[256])(void *);
static void *gpio_args[256];
static int gpio_interrupts[256], gpio_types[256];
static int irq_mask;
uint32_t __get_PRIMASK(void) { return (uint32_t)irq_mask; }
void __disable_irq(void) { irq_mask = 1; }
void __set_PRIMASK(uint32_t m) { irq_mask = (int)m; }
int gpio_install_isr_service(int flags) {
  (void)flags;
  return model_result();
}
int gpio_isr_handler_add(int p, void (*fn)(void *), void *arg) {
  gpio_handlers[p] = fn;
  gpio_args[p] = arg;
  return model_result();
}
int gpio_isr_handler_remove(int p) {
  gpio_handlers[p] = NULL;
  return model_result();
}
int gpio_set_intr_type(int p, int type) {
  gpio_types[p] = type;
  return model_result();
}
int gpio_intr_enable(int p) {
  gpio_interrupts[p] = 1;
  return model_result();
}
int gpio_intr_disable(int p) {
  gpio_interrupts[p] = 0;
  return model_result();
}
/* An edge to `edge_level` latches the interrupt only when the configured
   hardware trigger includes that edge. The handler then samples
   `sampled_level`: equal to the edge for a slow signal, opposite for a pulse
   that ended before the handler ran. */
static void model_gpio_transition(int p, int edge_level, int sampled_level) {
  cs_level = sampled_level;gpio_levels[p]=sampled_level;
#if defined(NILFRAMEWORK_ESP32)
  int type = gpio_types[p];
  if (gpio_interrupts[p] && gpio_handlers[p] &&
      (type == GPIO_INTR_ANYEDGE || type == (edge_level ? GPIO_INTR_POSEDGE : GPIO_INTR_NEGEDGE)))
    gpio_handlers[p](gpio_args[p]);
#else
  extern void hex_stm32_gpio_exti(uint16_t);
  if (model_gpio_ports[p / 16])
    {if(sampled_level)model_gpio_ports[p/16]->level|=1u<<(p%16);else model_gpio_ports[p/16]->level&=~(1u<<(p%16));}
  uint32_t mode = model_exti_modes[p % 16];
  /* Lines without an EXTI trigger still reach the adapter: it must ignore them. */
  if ((mode != GPIO_MODE_IT_RISING && mode != GPIO_MODE_IT_FALLING && mode != GPIO_MODE_IT_RISING_FALLING) ||
      mode == GPIO_MODE_IT_RISING_FALLING || mode == (edge_level ? GPIO_MODE_IT_RISING : GPIO_MODE_IT_FALLING))
    hex_stm32_gpio_exti((uint16_t)(1u << (p % 16)));
#endif
}
void model_gpio_raise(int p, int level) { model_gpio_transition(p, level, level); }
void model_gpio_pulse(int p, int level) { model_gpio_transition(p, level, !level); }
typedef struct {
  void *handle;
  spi_transaction_t *t;
  int ready;
} QueuedSpi;
static QueuedSpi queued[4];
int spi_device_queue_trans(void *h, spi_transaction_t *t, uint32_t timeout) {
  (void)timeout;
  int e = model_result();
  if (e)
    return e;
  for (int j = 0; j < 4; j++)
    if (!queued[j].t) {
      queued[j] = (QueuedSpi){h, t, 0};
      return 0;
    }
  return ESP_ERR_TIMEOUT;
}
int spi_device_get_trans_result(void *h, spi_transaction_t **t,
                                uint32_t timeout) {
  (void)timeout;
  for (int j = 0; j < 4; j++)
    if (queued[j].handle == h && queued[j].t && queued[j].ready) {
      *t = queued[j].t;
      queued[j].t = NULL;
      return 0;
    }
  return ESP_ERR_TIMEOUT;
}
static void (*workers[4])(void *);
static void *worker_args[4];
int xTaskCreate(void (*fn)(void *), const char *name, uint32_t stack, void *arg,
                unsigned priority, void *handle) {
  (void)name;
  (void)stack;
  (void)priority;
  (void)handle;
  int e = model_result();
  if (e)
    return 0;
  for (int j = 0; j < 4; j++)
    if (!workers[j]) {
      workers[j] = fn;
      worker_args[j] = arg;
      return pdPASS;
    }
  return 0;
}
void vTaskDelete(void *handle) { (void)handle; }
unsigned uxTaskPriorityGet(void *handle) {
  (void)handle;
  return 1;
}
typedef struct {
  void *h;
  int kind, n;
  uint8_t *w, *r;
} DmaOp;
static DmaOp dma_ops[4];
int model_hold_abort, model_partial_start;
static DMA_Stream_TypeDef streams[4];
static DMA_HandleTypeDef dma_handles[4];
void model_dma_setup(SPI_HandleTypeDef *s, I2C_HandleTypeDef *i) {
  for (int j = 0; j < 4; j++) {
    streams[j].CR = 0;
    dma_handles[j].Instance = &streams[j];
    dma_handles[j].Init = (DMA_InitTypeDef){
        .Direction = j % 2 ? DMA_PERIPH_TO_MEMORY : DMA_MEMORY_TO_PERIPH,
        .MemInc = DMA_MINC_ENABLE};
  }
  s->hdmatx = &dma_handles[0];
  s->hdmarx = &dma_handles[1];
  i->hdmatx = &dma_handles[2];
  i->hdmarx = &dma_handles[3];
}
static int dma_start(void *h, int kind, uint8_t *w, uint8_t *r, int n) {
  int e = model_result();
  if (e)
    return e;
  for (int j = 0; j < 4; j++)
    if (!dma_ops[j].h) {
      dma_ops[j] = (DmaOp){h, kind, n, w, r};
      if (kind) {
        I2C_HandleTypeDef *i = h;
        i->state = 1;
        if (w)
          i->hdmatx->Instance->CR = 1;
        if (r)
          i->hdmarx->Instance->CR = 1;
      } else {
        SPI_HandleTypeDef *s = h;
        s->state = 1;
        s->hdmatx->Instance->CR = 1;
        if (r)
          s->hdmarx->Instance->CR = 1;
      }
      if (model_partial_start) {
        model_partial_start = 0;
        return HAL_ERROR;
      }
      return HAL_OK;
    }
  return HAL_BUSY;
}
int HAL_SPI_Transmit_DMA(SPI_HandleTypeDef *h, uint8_t *w, uint16_t n) {
  return dma_start(h, 0, w, NULL, n);
}
int HAL_SPI_TransmitReceive_DMA(SPI_HandleTypeDef *h, uint8_t *w, uint8_t *r,
                                uint16_t n) {
  return dma_start(h, 0, w, r, n);
}
int HAL_SPI_Abort(SPI_HandleTypeDef *h) {
  if (model_hold_abort)
    return HAL_TIMEOUT;
  for (int j = 0; j < 4; j++)
    if (dma_ops[j].h == h)
      dma_ops[j].h = NULL;
  h->state = 0;
  h->hdmatx->Instance->CR = 0;
  h->hdmarx->Instance->CR = 0;
  return HAL_OK;
}
int HAL_SPI_GetState(SPI_HandleTypeDef *h) { return h->state; }
uint32_t HAL_SPI_GetError(SPI_HandleTypeDef *h) { return h->error; }
int HAL_DMA_Abort(DMA_HandleTypeDef *h) {
  if (model_hold_abort)
    return HAL_TIMEOUT;
  h->Instance->CR = 0;
  for (int j = 0; j < 4; j++)
    if (dma_ops[j].h && dma_ops[j].kind) {
      I2C_HandleTypeDef *i = dma_ops[j].h;
      if (!i->hdmatx->Instance->CR && !i->hdmarx->Instance->CR)
        dma_ops[j].h = NULL;
    }
  return HAL_OK;
}
int HAL_I2C_Master_Transmit_DMA(I2C_HandleTypeDef *h, uint16_t a, uint8_t *w,
                                uint16_t n) {
  wire_address = a;
  return dma_start(h, 1, w, NULL, n);
}
int HAL_I2C_Master_Receive_DMA(I2C_HandleTypeDef *h, uint16_t a, uint8_t *r,
                               uint16_t n) {
  wire_address = a;
  return dma_start(h, 1, NULL, r, n);
}
int HAL_I2C_Master_Seq_Transmit_DMA(I2C_HandleTypeDef *h, uint16_t a,
                                    uint8_t *w, uint16_t n, uint32_t option) {
  if (option != I2C_FIRST_FRAME)
    return HAL_ERROR;
  repeated++;
  return HAL_I2C_Master_Transmit_DMA(h, a, w, n);
}
int HAL_I2C_Master_Seq_Receive_DMA(I2C_HandleTypeDef *h, uint16_t a, uint8_t *r,
                                   uint16_t n, uint32_t option) {
  if (option != I2C_LAST_FRAME)
    return HAL_ERROR;
  return HAL_I2C_Master_Receive_DMA(h, a, r, n);
}
void model_step(void) {
  for (int j = 0; j < 4; j++) {
    if (queued[j].t && !queued[j].ready) {
      spi_device_transmit(queued[j].handle, queued[j].t);
      queued[j].ready = 1;
    }
    if (workers[j]) {
      void (*fn)(void *) = workers[j];
      void *arg = worker_args[j];
      workers[j] = NULL;
      fn(arg);
    }
    DmaOp *d = &dma_ops[j];
    if (!d->h)
      continue;
    if (d->kind) {
      I2C_HandleTypeDef *h = d->h;
      if (d->r)
        for (int k = 0; k < d->n; k++)
          d->r[k] = (uint8_t)(0x40 + k);
      h->state = 0;
      h->hdmatx->Instance->CR = 0;
      h->hdmarx->Instance->CR = 0;
    } else {
      SPI_HandleTypeDef *h = d->h;
      if (d->r)
        copy(d->r, d->w, (size_t)d->n * (h->Init.DataSize ? 2 : 1));
      h->state = 0;
      h->hdmatx->Instance->CR = 0;
      h->hdmarx->Instance->CR = 0;
    }
    d->h = NULL;
  }
}
void model_advance_ms(unsigned ms) {
#if defined(NILFRAMEWORK_ESP32)
  tick += ms * 1000;
#else
  tick += ms;
#endif
}
