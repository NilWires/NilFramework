#include "sdk_model.h"
static GPIO_TypeDef *model_gpio_ports[16];
static uint32_t model_exti_modes[16];
static int gpio_levels[256];
/* Explicit synthetic clock fixture. This is not an ESP chip emulator. */
int esp_clk_tree_src_get_freq_hz(int source,int precision,uint32_t *hz){
  (void)source;(void)precision;*hz=80000000;return model_result();
}
int spi_hal_master_cal_clock(int source,int requested,int duty){
  (void)duty;return requested==1?source/(16*64):source;
}
static void copy(void *dst, const void *src, size_t n) {
  uint8_t *d = dst;
  const uint8_t *s = src;
  for (size_t j = 0; j < n; j++)
    d[j] = s[j];
}
int calls, fail_next, repeated, cs_level, wire_address, spi_bits, spi_order;
int fail_call1, fail_value1, fail_call2, fail_value2, hold_sequence;
uint8_t first_wire_byte;
static int tokens[32], next_token;
static void *token(void) { return &tokens[(next_token++) % 32]; }
int model_result(void) {
  calls++;
  int r = fail_next;
  fail_next = 0;
  if (calls == fail_call1)
    r = fail_value1;
  if (calls == fail_call2)
    r = fail_value2;
  return r;
}
int gpio_config(const gpio_config_t *c) {
  (void)c;
  return model_result();
}
int gpio_reset_pin(int p) {
  (void)p;
  return model_result();
}
int gpio_get_level(int p) {
  (void)p;
  calls++;
  return gpio_levels[p];
}
int gpio_set_level(int p, int v) {
  (void)p;
  cs_level = v;gpio_levels[p]=v;
  return model_result();
}
int spi_bus_initialize(int b, const spi_bus_config_t *c, int dma) {
  (void)b;
  if (c->data4_io_num != -1 || c->data5_io_num != -1 || c->data6_io_num != -1 ||
      c->data7_io_num != -1 || dma != SPI_DMA_CH_AUTO)
    return ESP_ERR_INVALID_RESPONSE;
  return model_result();
}
int spi_bus_free(int b) {
  (void)b;
  return model_result();
}
int spi_bus_add_device(int b, const spi_device_interface_config_t *c,
                       void **out) {
  (void)b;
  spi_order = (c->flags & SPI_DEVICE_BIT_LSBFIRST) != 0;
  int e = model_result();
  if (!e)
    *out = token();
  return e;
}
int spi_bus_remove_device(void *p) {
  (void)p;
  return model_result();
}
int spi_device_transmit(void *p, spi_transaction_t *t) {
  (void)p;
  first_wire_byte = ((const uint8_t *)t->tx_buffer)[0];
  int e = model_result();
  if (!e && t->rx_buffer)
    copy(t->rx_buffer, t->tx_buffer, t->rxlength / 8);
  return e;
}
int i2c_new_master_bus(const i2c_master_bus_config_t *c, void **out) {
  (void)c;
  int e = model_result();
  if (!e)
    *out = token();
  return e;
}
int i2c_del_master_bus(void *p) {
  (void)p;
  return model_result();
}
int i2c_master_bus_add_device(void *b, const i2c_device_config_t *c,
                              void **out) {
  (void)b;
  int e = model_result();
  if (!e) {
    *out = token();
    *(int *)*out = c->device_address;
  }
  return e;
}
int i2c_master_bus_rm_device(void *p) {
  (void)p;
  return model_result();
}
static int receive(uint8_t *r, size_t n) {
  int e = model_result();
  if (!e)
    for (size_t j = 0; j < n; j++)
      r[j] = (uint8_t)(0x40 + j);
  return e;
}
int i2c_master_transmit_receive(void *h, const uint8_t *w, size_t wc,
                                uint8_t *r, size_t rc, int timeout) {
  wire_address = *(int *)h;
  (void)w;
  (void)wc;
  (void)timeout;
  repeated++;
  return receive(r, rc);
}
int i2c_master_transmit(void *h, const uint8_t *w, size_t n, int t) {
  wire_address = *(int *)h;
  (void)w;
  (void)n;
  (void)t;
  return model_result();
}
int i2c_master_receive(void *h, uint8_t *r, size_t n, int t) {
  wire_address = *(int *)h;
  (void)t;
  return receive(r, n);
}
static uint32_t tick;
#ifndef HEX_UART_SDK_WAIT
void vTaskDelay(uint32_t ticks) { tick += ticks * (1000000u / configTICK_RATE_HZ); }
#endif
int xPortInIsrContext(void) { return 0; }
uint32_t __get_IPSR(void) { return 0; }
#ifndef HEX_UART_SDK_WAIT
void HAL_Delay(uint32_t milliseconds) { tick += milliseconds; }
#endif
int64_t esp_timer_get_time(void) { return tick++; }
void esp_rom_delay_us(uint32_t us) { tick += us; }
void HAL_GPIO_Init(GPIO_TypeDef *p, GPIO_InitTypeDef *v) {
  for (int j = 0; j < 16; j++) {
    model_gpio_ports[j] = p;
    if (v->Pin & (1u << j))
      model_exti_modes[j] = v->Mode;
  }
  calls++;
}
void HAL_GPIO_DeInit(GPIO_TypeDef *p, uint32_t v) {
  (void)p;
  for (int j = 0; j < 16; j++)
    if (v & (1u << j))
      model_exti_modes[j] = 0;
  calls++;
}
int HAL_GPIO_ReadPin(GPIO_TypeDef *p, uint16_t mask) {
  (void)mask;
  calls++;
  return (p->level&mask)!=0;
}
void HAL_GPIO_WritePin(GPIO_TypeDef *p, uint16_t mask, int v) {
  (void)mask;
  if(v)p->level|=mask;else p->level&=~mask;
  cs_level = v;
  calls++;
}
int HAL_SPI_Init(SPI_HandleTypeDef *h) {
  spi_bits = h->Init.DataSize ? 16 : 8;
  spi_order = (int)h->Init.FirstBit;
  if (h->hdmatx) {
    h->hdmatx->Init.MemDataAlignment =
        h->Init.DataSize ? DMA_MDATAALIGN_HALFWORD : DMA_MDATAALIGN_BYTE;
    h->hdmatx->Init.PeriphDataAlignment =
        h->Init.DataSize ? DMA_PDATAALIGN_HALFWORD : DMA_PDATAALIGN_BYTE;
  }
  if (h->hdmarx) {
    h->hdmarx->Init.MemDataAlignment =
        h->Init.DataSize ? DMA_MDATAALIGN_HALFWORD : DMA_MDATAALIGN_BYTE;
    h->hdmarx->Init.PeriphDataAlignment =
        h->Init.DataSize ? DMA_PDATAALIGN_HALFWORD : DMA_PDATAALIGN_BYTE;
  }
  return model_result();
}
int HAL_SPI_DeInit(SPI_HandleTypeDef *h) {
  (void)h;
  return model_result();
}
int HAL_SPI_Transmit(SPI_HandleTypeDef *h, uint8_t *w, uint16_t n, uint32_t t) {
  (void)h;
  (void)w;
  (void)n;
  (void)t;
  return model_result();
}
int HAL_SPI_TransmitReceive(SPI_HandleTypeDef *h, uint8_t *w, uint8_t *r,
                            uint16_t n, uint32_t t) {
  (void)t;
  int e = model_result();
  if (!e)
    copy(r, w, (size_t)n * (h->Init.DataSize ? 2 : 1));
  return e;
}
int HAL_I2C_Init(I2C_HandleTypeDef *h) {
  h->state = 0;
  h->error = 0;
  return model_result();
}
int HAL_I2C_DeInit(I2C_HandleTypeDef *h) {
  h->state = 0;
  return model_result();
}
int HAL_I2C_GetState(I2C_HandleTypeDef *h) { return h->state; }
uint32_t HAL_I2C_GetError(I2C_HandleTypeDef *h) { return h->error; }
static int hal_i2c(I2C_HandleTypeDef *h, uint16_t address) {
  wire_address = address;
  int e = model_result();
  h->error = e == HAL_ERROR ? HAL_I2C_ERROR_AF : 0;
  return e;
}
int HAL_I2C_Master_Seq_Transmit_IT(I2C_HandleTypeDef *h, uint16_t a, uint8_t *w,
                                   uint16_t n, uint32_t option) {
  (void)w;
  (void)n;
  if (option != I2C_FIRST_FRAME)
    return HAL_ERROR;
  repeated++;
  int e = hal_i2c(h, a);
  if (!e && hold_sequence)
    h->state = 1;
  return e;
}
int HAL_I2C_Master_Seq_Receive_IT(I2C_HandleTypeDef *h, uint16_t a, uint8_t *r,
                                  uint16_t n, uint32_t option) {
  if (option != I2C_LAST_FRAME)
    return HAL_ERROR;
  int e = hal_i2c(h, a);
  if (!e)
    for (int j = 0; j < n; j++)
      r[j] = (uint8_t)(0x40 + j);
  return e;
}
int HAL_I2C_Master_Transmit(I2C_HandleTypeDef *h, uint16_t a, uint8_t *w,
                            uint16_t n, uint32_t t) {
  (void)w;
  (void)n;
  (void)t;
  return hal_i2c(h, a);
}
int HAL_I2C_Master_Receive(I2C_HandleTypeDef *h, uint16_t a, uint8_t *r,
                           uint16_t n, uint32_t t) {
  (void)t;
  int e = hal_i2c(h, a);
  if (!e)
    for (int j = 0; j < n; j++)
      r[j] = (uint8_t)(0x40 + j);
  return e;
}
uint32_t HAL_GetTick(void) { return tick++; }
int32_t hex_stm32_delay_us(int32_t us, int32_t yield) {
  (void)yield;
  tick += (uint32_t)us;
  return 0;
}

#include "async_model.inc"
