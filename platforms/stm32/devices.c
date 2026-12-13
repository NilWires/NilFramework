/* STM32Cube F4 HAL. Board owns clocks, MSP/AF setup, IRQ forwarding and
 * handles. */
#include "nilframework_port.h"
#if !defined(NILFRAMEWORK_STM32)
#error STM32 backend selected for another platform
#endif
#include "nilframework_stm32_hal.h"
int hx_spi_info(const HxPortConfig *c,int bus,int field){
 if(!c->spi[bus].instance || !c->spi[bus].peripheral_hz)return HX_UNSUPPORTED;
 uint32_t hz=c->spi[bus].peripheral_hz/(field?2u:256u);
 return hz>0 && hz<=INT32_MAX?(int)hz:HX_UNSUPPORTED;
}
typedef struct {
  SPI_HandleTypeDef *handle;
  const HxPortConfig *config;
  int cs, active;
} Spi;
static Spi devices[HX_DEVICES];
static int spi_refs[HX_BUSES], i2c_refs[HX_BUSES];
static SPI_HandleTypeDef *spi_orphans[HX_BUSES];
static I2C_HandleTypeDef *i2c_orphans[HX_BUSES];
static int i2c_fault[HX_BUSES];
uintptr_t hx_irq_lock(int isr) {
  (void)isr;
  uint32_t mask = __get_PRIMASK();
  __disable_irq();
  return mask;
}
void hx_irq_unlock(uintptr_t mask, int isr) {
  (void)isr;
  __set_PRIMASK((uint32_t)mask);
}
static int exti_pin[16], exti_used[16];
static const HxPortConfig *cached_config;
static GPIO_TypeDef *port(const HxPortConfig *c, int p) {
  return c->ports[p / 16];
}
static uint16_t mask(int p) { return (uint16_t)(1u << (p % 16)); }
/* Forward HAL_GPIO_EXTI_Callback's mask here; callbacks never enter managed
 * code. */
void hex_stm32_gpio_exti(uint16_t pins) {
  for (int j = 0; j < 16; j++)
    if ((pins & (1u << j)) && exti_used[j]) {
      int p = exti_pin[j];
      hex_port_gpio_edge(p,
                         HAL_GPIO_ReadPin(port(cached_config, p),
                                          (uint16_t)(1u << j)) == GPIO_PIN_SET);
    }
}
int hx_gpio_irq(const HxPortConfig *c, int p, int events, int mode) {
  int line = p % 16;
  if (exti_used[line] && exti_pin[line] != p)
    return events ? HX_BUSY : 0;
  if (!events) {
    if (exti_used[line]) {
      exti_used[line] = 0;
      HAL_GPIO_DeInit(port(c, p), mask(p));
      return hx_gpio_mode(c, p, mode);
    }
    return 0;
  }
  GPIO_InitTypeDef v = {.Pin = mask(p),
                        .Mode = events == 1   ? GPIO_MODE_IT_RISING
                                : events == 2 ? GPIO_MODE_IT_FALLING
                                              : GPIO_MODE_IT_RISING_FALLING,
                        .Pull = mode == 2   ? GPIO_PULLUP
                                : mode == 1 ? GPIO_PULLDOWN
                                            : GPIO_NOPULL,
                        .Speed = GPIO_SPEED_FREQ_LOW};
  cached_config = c;
  exti_pin[line] = p;
  exti_used[line] = 1;
  HAL_GPIO_Init(port(c, p), &v);
  return 0;
}
static int error(HAL_StatusTypeDef s) {
  return s == HAL_OK        ? 0
         : s == HAL_TIMEOUT ? HX_TIMEOUT
         : s == HAL_BUSY    ? HX_BUSY
                            : HX_IO;
}
int hx_gpio_supported(const HxPortConfig *c, int p, int m) {
  return port(c, p) != NULL && m >= 0 && m <= 5;
}
int hx_gpio_mode(const HxPortConfig *c, int p, int m) {
  GPIO_InitTypeDef v = {.Pin = mask(p),
                        .Mode = m < 3    ? GPIO_MODE_INPUT
                                : m == 3 ? GPIO_MODE_OUTPUT_PP
                                         : GPIO_MODE_OUTPUT_OD,
                        .Pull = (m == 2 || m == 5) ? GPIO_PULLUP
                                : m == 1           ? GPIO_PULLDOWN
                                                   : GPIO_NOPULL,
                        .Speed = GPIO_SPEED_FREQ_LOW};
  HAL_GPIO_Init(port(c, p), &v);
  return 0;
}
int hx_gpio_close(const HxPortConfig *c, int p) {
  HAL_GPIO_DeInit(port(c, p), mask(p));
  return 0;
}
int hx_gpio_read(const HxPortConfig *c, int p) {
  return HAL_GPIO_ReadPin(port(c, p), mask(p)) == GPIO_PIN_SET;
}
int hx_gpio_write(const HxPortConfig *c, int p, int v) {
  HAL_GPIO_WritePin(port(c, p), mask(p), v ? GPIO_PIN_SET : GPIO_PIN_RESET);
  return 0;
}
int hx_spi_open(const HxPortConfig *c, int b, int cs, int clock, int mode,
                int flow, int bits, int active, void **out) {
  SPI_HandleTypeDef *h = c->spi[b].instance;
  if (!h || !c->spi[b].peripheral_hz || (cs >= 0 && !port(c, cs)))
    return HX_ARGUMENT;
  if (spi_orphans[b])
    return HX_CLEANUP;
  Spi *s = NULL;
  for (int j = 0; j < HX_DEVICES; j++)
    if (!devices[j].handle) {
      s = &devices[j];
      break;
    }
  if (!s)
    return HX_LIMIT;
  static const uint32_t prescalers[]={SPI_BAUDRATEPRESCALER_2,SPI_BAUDRATEPRESCALER_4,SPI_BAUDRATEPRESCALER_8,SPI_BAUDRATEPRESCALER_16,SPI_BAUDRATEPRESCALER_32,SPI_BAUDRATEPRESCALER_64,SPI_BAUDRATEPRESCALER_128,SPI_BAUDRATEPRESCALER_256};
  uint32_t div=2;int index=0;
  while (c->spi[b].peripheral_hz / div > (uint32_t)clock && div < 256) {
    div *= 2;
    index++;
  }
  if (c->spi[b].peripheral_hz / div > (uint32_t)clock)
    return HX_UNSUPPORTED;
  if (!spi_refs[b]) {
    h->Init.Mode = SPI_MODE_MASTER;
    h->Init.Direction = SPI_DIRECTION_2LINES;
    h->Init.DataSize = bits == 8 ? SPI_DATASIZE_8BIT : SPI_DATASIZE_16BIT;
    h->Init.CLKPolarity = (mode & 2) ? SPI_POLARITY_HIGH : SPI_POLARITY_LOW;
    h->Init.CLKPhase = (mode & 1) ? SPI_PHASE_2EDGE : SPI_PHASE_1EDGE;
    h->Init.NSS = SPI_NSS_SOFT;
    h->Init.BaudRatePrescaler = prescalers[index];
    h->Init.FirstBit = flow ? SPI_FIRSTBIT_LSB : SPI_FIRSTBIT_MSB;
    h->Init.TIMode = SPI_TIMODE_DISABLE;
    h->Init.CRCCalculation = SPI_CRCCALCULATION_DISABLE;
    HAL_StatusTypeDef e = HAL_SPI_Init(h);
    if (e != HAL_OK) {
      if (HAL_SPI_DeInit(h) != HAL_OK) {
        spi_orphans[b] = h;
        return HX_CLEANUP;
      }
      return error(e);
    }
  }
  if (cs >= 0) {
    hx_gpio_write(c, cs, !active);
    hx_gpio_mode(c, cs, 3);
  }
  *s = (Spi){.handle = h, .config = c, .cs = cs, .active = active};
  spi_refs[b]++;
  *out = s;
  return 0;
}
int hx_spi_close(const HxPortConfig *c, int b, void *native, int last) {
  Spi *s = native;
  if (last) {
    int e = error(HAL_SPI_DeInit(s->handle));
    if (e < 0)
      return e;
  }
  if (s->cs >= 0)
    hx_gpio_close(c, s->cs);
  s->handle = NULL;
  spi_refs[b]--;
  return 0;
}
int hx_spi_transfer(const HxPortConfig *c, void *native, const void *w, void *r,
                    int n, int op, int bits) {
  Spi *s = native;
  if (n > 65535)
    return HX_LIMIT;
  if (w && r && w != r) {
    uintptr_t a = (uintptr_t)w, b = (uintptr_t)r;
    size_t bytes = (size_t)n * (bits / 8);
    if ((a < b ? b - a : a - b) < bytes)
      return HX_UNSUPPORTED;
  }
  /* HAL 16-bit accesses require aligned buffers, guaranteed by managed
   * ushort[]. */
  if (bits == 16 && (((uintptr_t)w | (uintptr_t)r) & 1))
    return HX_ARGUMENT;
  if (s->cs >= 0)
    hx_gpio_write(c, s->cs, s->active);
  HAL_StatusTypeDef e;
  if (op == 0)
    e = HAL_SPI_Transmit(s->handle, (uint8_t *)w, (uint16_t)n, c->timeout_ms);
  else if (op == 1) {
    /* HAL master Receive aliases RX as TX. Explicit zero fill gives
     * deterministic dummy bytes. */
    uint8_t *dst = r;
    for (int j = 0; j < n * (bits / 8); j++)
      dst[j] = 0;
    e = HAL_SPI_TransmitReceive(s->handle, r, r, (uint16_t)n, c->timeout_ms);
  } else
    e = HAL_SPI_TransmitReceive(s->handle, (uint8_t *)w, r, (uint16_t)n,
                                c->timeout_ms);
  if (s->cs >= 0)
    hx_gpio_write(c, s->cs, !s->active);
  return error(e);
}
static int restore_i2c(const HxPortConfig *c, I2C_HandleTypeDef *h) {
  int e = error(HAL_I2C_Init(h));
  if (e < 0) return e;
#if defined(NILFRAMEWORK_STM32_G0) || defined(NILFRAMEWORK_STM32_G4)
  int bus = -1;
  for (int j=0;j<HX_BUSES;j++) if(c->i2c[j].instance==h) bus=j;
  if (bus<0) return HX_ARGUMENT;
  int sda=c->i2c[bus].sda,scl=c->i2c[bus].scl;
  GPIO_TypeDef *dp=port(c,sda),*cp=port(c,scl);
  uint16_t dm=mask(sda),cm=mask(scl);
  if(HAL_GPIO_ReadPin(dp,dm)==GPIO_PIN_SET && HAL_GPIO_ReadPin(cp,cm)==GPIO_PIN_SET) return 0;
  /* Exclusive-controller bus clear after a stopped/aborted transaction. Never
   * drive either line high: release open-drain outputs and observe pull-ups.
   * Call only after DMA is quiescent; this function does not release buffers. */
  if(HAL_I2C_DeInit(h)!=HAL_OK) return HX_IO;
  HAL_GPIO_WritePin(dp,dm,GPIO_PIN_SET);HAL_GPIO_WritePin(cp,cm,GPIO_PIN_SET);
  GPIO_InitTypeDef g={.Mode=GPIO_MODE_OUTPUT_OD,.Pull=GPIO_PULLUP,.Speed=GPIO_SPEED_FREQ_LOW};
  g.Pin=dm;HAL_GPIO_Init(dp,&g);g.Pin=cm;HAL_GPIO_Init(cp,&g);
  int clear=0;
  for(int pulse=0;pulse<9;pulse++) {
    /* A temporarily high data bit is not proof that the target released the
     * transaction. Complete all nine clocks so the released SDA supplies NACK. */
    HAL_GPIO_WritePin(cp,cm,GPIO_PIN_RESET);HAL_Delay(1);
    HAL_GPIO_WritePin(cp,cm,GPIO_PIN_SET);
    for(int wait=0;wait<5 && HAL_GPIO_ReadPin(cp,cm)!=GPIO_PIN_SET;wait++) HAL_Delay(1);
    if(HAL_GPIO_ReadPin(cp,cm)!=GPIO_PIN_SET) goto restored;
    HAL_Delay(1);
  }
  /* STOP: SDA rises only after SCL was released and observed high. */
  HAL_GPIO_WritePin(cp,cm,GPIO_PIN_RESET);HAL_GPIO_WritePin(dp,dm,GPIO_PIN_RESET);HAL_Delay(1);
  HAL_GPIO_WritePin(cp,cm,GPIO_PIN_SET);
  for(int wait=0;wait<5 && HAL_GPIO_ReadPin(cp,cm)!=GPIO_PIN_SET;wait++) HAL_Delay(1);
  if(HAL_GPIO_ReadPin(cp,cm)!=GPIO_PIN_SET) goto restored;
  HAL_Delay(1);HAL_GPIO_WritePin(dp,dm,GPIO_PIN_SET);HAL_Delay(1);
  clear=HAL_GPIO_ReadPin(dp,dm)==GPIO_PIN_SET;
restored:
  /* Leave GPIOs released even when an external device holds a line low. */
  HAL_GPIO_WritePin(dp,dm,GPIO_PIN_SET);HAL_GPIO_WritePin(cp,cm,GPIO_PIN_SET);
  e=error(HAL_I2C_Init(h));
  return e<0?e:clear?0:HX_TIMEOUT;
#else
  (void)c;return 0;
#endif
}
int hx_i2c_open(const HxPortConfig *c, int b, int address, int speed,
                void **out) {
  (void)address;
  I2C_HandleTypeDef *h = c->i2c[b].instance;
  if (!h)
    return HX_ARGUMENT;
  if (i2c_orphans[b] || i2c_fault[b])
    return HX_CLEANUP;
#if !HX_STM32_MODERN
  if(speed>1)return HX_UNSUPPORTED;
#else
  /* Board precomputes TIMINGR for its configured bus speed/PCLK/rise/fall.
     The common port layer already rejects a request with a different speed. */
  if(!h->Init.Timing)return HX_ARGUMENT;
#endif
  if (!i2c_refs[b]) {
#if !HX_STM32_MODERN
    h->Init.ClockSpeed = speed ? 400000 : 100000;
    h->Init.DutyCycle = I2C_DUTYCYCLE_2;
#else
    (void)speed;
#endif
    h->Init.AddressingMode = I2C_ADDRESSINGMODE_7BIT;
    h->Init.DualAddressMode = I2C_DUALADDRESS_DISABLE;
    h->Init.GeneralCallMode = I2C_GENERALCALL_DISABLE;
    h->Init.NoStretchMode = I2C_NOSTRETCH_DISABLE;
    int e = restore_i2c(c,h);
    if (e < 0) {
      if (HAL_I2C_DeInit(h) != HAL_OK) {
        i2c_orphans[b] = h;
        return HX_CLEANUP;
      }
      return e;
    }
  }
  i2c_refs[b]++;
  *out = h;
  return 0;
}
int hx_i2c_close(const HxPortConfig *c, int b, void *native, int last) {
  (void)c;
  if (last) {
    int e = error(HAL_I2C_DeInit(native));
    if (e < 0)
      return e;
    i2c_fault[b] = 0;
  }
  i2c_refs[b]--;
  return 0;
}
static HAL_StatusTypeDef wait_i2c(I2C_HandleTypeDef *h, uint32_t start,
                                  uint32_t timeout) {
  while (HAL_I2C_GetState(h) != HAL_I2C_STATE_READY) {
    if ((uint32_t)(HAL_GetTick() - start) >= timeout) {
      /* Disable peripheral/interrupt sources before borrowed buffers may go out
         of scope. The board MSP deinit must also disable/clear its I2C IRQs. */
      HAL_I2C_DeInit(h);
      return HAL_TIMEOUT;
    }
  }
  return HAL_I2C_GetError(h) == HAL_I2C_ERROR_NONE ? HAL_OK : HAL_ERROR;
}
int hx_i2c_transfer(const HxPortConfig *c, void *native, int address,
                    const uint8_t *w, int wc, uint8_t *r, int rc, int op,
                    int *count) {
  (void)op;
  I2C_HandleTypeDef *h = native;
  if (wc > 65535 || rc > 65535)
    return HX_LIMIT;
  int bus = -1;
  for (int b = 0; b < HX_BUSES; b++)
    if (c->i2c[b].instance == h)
      bus = b;
  if (bus < 0 || i2c_fault[bus])
    return HX_IO;
  uint16_t addr = (uint16_t)(address << 1);
  HAL_StatusTypeDef e;
  uint32_t start = HAL_GetTick();
  if (wc && rc) {
    e = HAL_I2C_Master_Seq_Transmit_IT(h, addr, (uint8_t *)w, (uint16_t)wc,
                                       I2C_FIRST_FRAME);
    if (e == HAL_OK)
      e = wait_i2c(h, start, c->timeout_ms);
    if (e == HAL_OK) {
      e = HAL_I2C_Master_Seq_Receive_IT(h, addr, r, (uint16_t)rc,
                                        I2C_LAST_FRAME);
      if (e == HAL_OK)
        e = wait_i2c(h, start, c->timeout_ms);
    }
  } else if (wc)
    e = HAL_I2C_Master_Transmit(h, addr, (uint8_t *)w, (uint16_t)wc,
                                c->timeout_ms);
  else
    e = HAL_I2C_Master_Receive(h, addr, r, (uint16_t)rc, c->timeout_ms);
  uint32_t err = HAL_I2C_GetError(h);
  if (e != HAL_OK) {
    if (HAL_I2C_DeInit(h) != HAL_OK || restore_i2c(c,h) < 0)
      i2c_fault[bus] = 1;
  }
  /* Byte count on failed HAL operations is deliberately unknown, not guessed.
   */
  *count = e == HAL_OK ? wc + rc : 0;
  return e == HAL_OK                ? 1
         : e == HAL_TIMEOUT         ? 2
         : (err & HAL_I2C_ERROR_AF) ? 4
                                    : 0;
}
int64_t hex_clock_ticks(void) {
  static uint32_t last;
  static uint64_t epoch;
  /* Called by both the owner scheduler and GPIO ISR capture. PRIMASK locking
     is nestable and prevents torn epoch/last updates on this 32-bit target. */
  uintptr_t saved = hx_irq_lock(0);
  uint32_t now = HAL_GetTick();
  if (now < last)
    epoch += UINT64_C(1) << 32;
  last = now;
  int64_t ticks = (int64_t)(epoch + now) * 10000;
  hx_irq_unlock(saved, 0);
  return ticks;
}
/* Microsecond delay requires a board-supplied calibrated implementation;
   HAL_Delay is too coarse. No successful no-op fallback is provided. */
extern int32_t hex_stm32_delay_us(int32_t us, int32_t yield);
int32_t hex_delay_microseconds(int32_t us, int32_t yield) {
  return us < 0 ? HX_ARGUMENT : hex_stm32_delay_us(us, yield);
}
int32_t hex_thread_sleep_ms(int32_t milliseconds) {
  if (milliseconds < 0 || __get_IPSR() || __get_PRIMASK()) return HX_ARGUMENT;
  if (milliseconds) {
    // Bound each gap between samples to < 2^32 ms even when callers issue
    // consecutive long sleeps, so the extended HAL tick cannot miss a wrap.
    (void)hex_clock_ticks();
    HAL_Delay((uint32_t)milliseconds);
    (void)hex_clock_ticks();
  }
  return 0;
}
int hx_port_cleanup(void) {
  for (int b = 0; b < HX_BUSES; b++) {
    if (spi_orphans[b]) {
      int e = error(HAL_SPI_DeInit(spi_orphans[b]));
      if (e < 0)
        return e;
      spi_orphans[b] = NULL;
    }
    if (i2c_orphans[b]) {
      int e = error(HAL_I2C_DeInit(i2c_orphans[b]));
      if (e < 0)
        return e;
      i2c_orphans[b] = NULL;
    }
  }
  return 0;
}
#include "async.inc"
