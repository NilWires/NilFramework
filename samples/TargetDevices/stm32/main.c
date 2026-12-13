#include "nilframework_port.h"
#include "stm32f4xx_hal.h"
SPI_HandleTypeDef hspi1;
I2C_HandleTypeDef hi2c1;
static DMA_HandleTypeDef stx, srx, itx, irx;
extern volatile int hex_demo_enable, hex_demo_result;
extern int hex_target_run(void);
void SysTick_Handler(void) { HAL_IncTick(); }
void DMA2_Stream3_IRQHandler(void) { HAL_DMA_IRQHandler(&stx); }
void DMA2_Stream0_IRQHandler(void) { HAL_DMA_IRQHandler(&srx); }
void DMA1_Stream6_IRQHandler(void) { HAL_DMA_IRQHandler(&itx); }
void DMA1_Stream0_IRQHandler(void) { HAL_DMA_IRQHandler(&irx); }
void I2C1_EV_IRQHandler(void) { HAL_I2C_EV_IRQHandler(&hi2c1); }
void I2C1_ER_IRQHandler(void) { HAL_I2C_ER_IRQHandler(&hi2c1); }
void HAL_GPIO_EXTI_Callback(uint16_t p) { hex_stm32_gpio_exti(p); }
void EXTI2_IRQHandler(void) { HAL_GPIO_EXTI_IRQHandler(GPIO_PIN_2); }
static void dma(DMA_HandleTypeDef *h, DMA_Stream_TypeDef *stream,
                unsigned channel, unsigned direction, IRQn_Type irq) {
  h->Instance = stream;
  h->Init.Channel = channel;
  h->Init.Direction = direction;
  h->Init.PeriphInc = DMA_PINC_DISABLE;
  h->Init.MemInc = DMA_MINC_ENABLE;
  h->Init.PeriphDataAlignment = DMA_PDATAALIGN_BYTE;
  h->Init.MemDataAlignment = DMA_MDATAALIGN_BYTE;
  h->Init.Mode = DMA_NORMAL;
  h->Init.Priority = DMA_PRIORITY_LOW;
  h->Init.FIFOMode = DMA_FIFOMODE_DISABLE;
  HAL_DMA_Init(h);
  HAL_NVIC_SetPriority(irq, 2, 0);
  HAL_NVIC_EnableIRQ(irq);
}
void HAL_SPI_MspInit(SPI_HandleTypeDef *h) {
  __HAL_RCC_SPI1_CLK_ENABLE();
  __HAL_RCC_GPIOA_CLK_ENABLE();
  __HAL_RCC_DMA2_CLK_ENABLE();
  GPIO_InitTypeDef p = {.Pin = GPIO_PIN_5 | GPIO_PIN_6 | GPIO_PIN_7,
                        .Mode = GPIO_MODE_AF_PP,
                        .Pull = GPIO_NOPULL,
                        .Speed = GPIO_SPEED_FREQ_HIGH,
                        .Alternate = GPIO_AF5_SPI1};
  HAL_GPIO_Init(GPIOA, &p);
  dma(&stx, DMA2_Stream3, DMA_CHANNEL_3, DMA_MEMORY_TO_PERIPH,
      DMA2_Stream3_IRQn);
  dma(&srx, DMA2_Stream0, DMA_CHANNEL_3, DMA_PERIPH_TO_MEMORY,
      DMA2_Stream0_IRQn);
  __HAL_LINKDMA(h, hdmatx, stx);
  __HAL_LINKDMA(h, hdmarx, srx);
}
void HAL_SPI_MspDeInit(SPI_HandleTypeDef *h) {
  (void)h;
  HAL_NVIC_DisableIRQ(DMA2_Stream3_IRQn);
  HAL_NVIC_DisableIRQ(DMA2_Stream0_IRQn);
  HAL_NVIC_ClearPendingIRQ(DMA2_Stream3_IRQn);
  HAL_NVIC_ClearPendingIRQ(DMA2_Stream0_IRQn);
  __HAL_RCC_SPI1_CLK_DISABLE();
}
void HAL_I2C_MspInit(I2C_HandleTypeDef *h) {
  __HAL_RCC_I2C1_CLK_ENABLE();
  __HAL_RCC_GPIOB_CLK_ENABLE();
  __HAL_RCC_DMA1_CLK_ENABLE();
  GPIO_InitTypeDef p = {.Pin = GPIO_PIN_8 | GPIO_PIN_9,
                        .Mode = GPIO_MODE_AF_OD,
                        .Pull = GPIO_NOPULL,
                        .Speed = GPIO_SPEED_FREQ_HIGH,
                        .Alternate = GPIO_AF4_I2C1};
  HAL_GPIO_Init(GPIOB, &p);
  dma(&itx, DMA1_Stream6, DMA_CHANNEL_1, DMA_MEMORY_TO_PERIPH,
      DMA1_Stream6_IRQn);
  dma(&irx, DMA1_Stream0, DMA_CHANNEL_1, DMA_PERIPH_TO_MEMORY,
      DMA1_Stream0_IRQn);
  __HAL_LINKDMA(h, hdmatx, itx);
  __HAL_LINKDMA(h, hdmarx, irx);
  HAL_NVIC_SetPriority(I2C1_EV_IRQn, 2, 0);
  HAL_NVIC_SetPriority(I2C1_ER_IRQn, 2, 0);
  HAL_NVIC_EnableIRQ(I2C1_EV_IRQn);
  HAL_NVIC_EnableIRQ(I2C1_ER_IRQn);
}
void HAL_I2C_MspDeInit(I2C_HandleTypeDef *h) {
  (void)h;
  IRQn_Type irqs[] = {I2C1_EV_IRQn, I2C1_ER_IRQn, DMA1_Stream6_IRQn,
                      DMA1_Stream0_IRQn};
  for (unsigned j = 0; j < 4; j++) {
    HAL_NVIC_DisableIRQ(irqs[j]);
    HAL_NVIC_ClearPendingIRQ(irqs[j]);
  }
  __HAL_RCC_I2C1_CLK_DISABLE();
}
int32_t hex_stm32_delay_us(int32_t us, int32_t yield) {
  (void)yield;
  CoreDebug->DEMCR |= CoreDebug_DEMCR_TRCENA_Msk;
  DWT->CTRL |= DWT_CTRL_CYCCNTENA_Msk;
  while (us--) {
    uint32_t start = DWT->CYCCNT;
    while ((uint32_t)(DWT->CYCCNT - start) < SystemCoreClock / 1000000) {
    }
  }
  return 0;
}
void hex_demo_service(void) { __WFI(); }
void _init(void) {}
void _fini(void) {}
int main(void) {
  HAL_Init();
  while (!hex_demo_enable)
    __WFI();
  __HAL_RCC_GPIOA_CLK_ENABLE();
  __HAL_RCC_GPIOB_CLK_ENABLE();
  __HAL_RCC_SYSCFG_CLK_ENABLE();
  hspi1.Instance = SPI1;
  hi2c1.Instance = I2C1;
  HxPortConfig c = {
      .pin_count = 32, .allowed = {0xffffffff}, .timeout_ms = 1000};
  c.ports[0] = GPIOA;
  c.ports[1] = GPIOB;
  c.spi[0] = (HxSpiBus){.sck = 5,
                        .mosi = 7,
                        .miso = 6,
                        .instance = &hspi1,
                        .peripheral_hz = 16000000};
  c.spi[1] = (HxSpiBus){.sck = -1, .mosi = -1, .miso = -1};
  c.i2c[0] = (HxI2cBus){.sda = 24, .scl = 25, .instance = &hi2c1, .speed = 1};
  c.i2c[1] = (HxI2cBus){.sda = -1, .scl = -1};
  hex_demo_result = hex_port_init(&c);
  if (!hex_demo_result)
    hex_demo_result = hex_target_run();
  for (;;)
    __WFI();
}
