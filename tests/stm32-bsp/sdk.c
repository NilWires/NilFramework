/* Real matched G4 HAL/CMSIS types, model SDK calls only. No HAL body or
   electrical behavior is claimed executed by this spy. */
#include "nilframework_stm32_hal.h"
#include "board_config.h"
#include <limits.h>
uint32_t SystemCoreClock=16000000;
volatile uint32_t model_dwt_reads;
static int init_calls,dma_inits,dma_deinits,fail_clock,fail_dma;
#ifndef HX_BSP_INTEGRATION
static int ready;
#endif
static int dma_irqs,spi_irqs,i2c_events,i2c_errors;
#ifndef HX_BSP_INTEGRATION
static int exti_mask;
#endif
static uint32_t pending_exti,ticks;
static unsigned enabled[256],gpio_af[3][16];
extern void DMA1_Channel1_IRQHandler(void),DMA1_Channel2_IRQHandler(void),DMA1_Channel3_IRQHandler(void),DMA1_Channel4_IRQHandler(void);
extern void SPI1_IRQHandler(void),I2C1_EV_IRQHandler(void),I2C1_ER_IRQHandler(void),EXTI15_10_IRQHandler(void);
extern int32_t hex_stm32_delay_us(int32_t,int32_t);
static unsigned irq_index(IRQn_Type n){return (unsigned)((int)n+16);}
HAL_StatusTypeDef HAL_Init(void){init_calls++;return HAL_OK;}
void HAL_IncTick(void){ticks++;}
uint32_t HAL_GetTick(void){
#ifdef HX_BSP_INTEGRATION
    extern void model_bsp_advance(uint32_t);ticks++;model_bsp_advance(ticks);
#endif
    return ticks;
}
void HAL_Delay(uint32_t ms){ticks+=ms;}
HAL_StatusTypeDef HAL_RCC_OscConfig(const RCC_OscInitTypeDef *p)
{return p->OscillatorType==RCC_OSCILLATORTYPE_HSI && p->HSIState==RCC_HSI_ON && p->PLL.PLLState==RCC_PLL_NONE?HAL_OK:HAL_ERROR;}
HAL_StatusTypeDef HAL_RCC_ClockConfig(const RCC_ClkInitTypeDef *p,uint32_t latency)
{return !fail_clock && p->SYSCLKSource==RCC_SYSCLKSOURCE_HSI && p->AHBCLKDivider==RCC_SYSCLK_DIV1 && p->APB1CLKDivider==RCC_HCLK_DIV1 && p->APB2CLKDivider==RCC_HCLK_DIV1 && latency==FLASH_LATENCY_0?HAL_OK:HAL_ERROR;}
uint32_t HAL_RCC_GetPCLK2Freq(void){return SystemCoreClock;}
HAL_StatusTypeDef HAL_RCCEx_PeriphCLKConfig(const RCC_PeriphCLKInitTypeDef *p)
{return p->PeriphClockSelection==RCC_PERIPHCLK_I2C1 && p->I2c1ClockSelection==RCC_I2C1CLKSOURCE_HSI?HAL_OK:HAL_ERROR;}
void HAL_PWREx_DisableUCPDDeadBattery(void){PWR->CR3|=PWR_CR3_UCPD_DBDIS;}
void HAL_NVIC_EnableIRQ(IRQn_Type n){unsigned i=irq_index(n);if(i<256)enabled[i]=1;}
void HAL_NVIC_DisableIRQ(IRQn_Type n){unsigned i=irq_index(n);if(i<256)enabled[i]=0;}
void HAL_NVIC_ClearPendingIRQ(IRQn_Type n){(void)n;}
void HAL_NVIC_SetPriority(IRQn_Type n,uint32_t priority,uint32_t sub){(void)n;if(priority!=5 || sub)__builtin_trap();}
HAL_StatusTypeDef HAL_DMA_Init(DMA_HandleTypeDef *h)
{
    dma_inits++;
    if(dma_inits==fail_dma){h->Instance->CCR=DMA_CCR_EN;return HAL_ERROR;}
    if(!h->Instance || h->Init.PeriphInc!=DMA_PINC_DISABLE || h->Init.MemInc!=DMA_MINC_ENABLE || h->Init.PeriphDataAlignment!=DMA_PDATAALIGN_BYTE || h->Init.MemDataAlignment!=DMA_MDATAALIGN_BYTE || h->Init.Mode!=DMA_NORMAL)return HAL_ERROR;
    h->Instance->CCR=0;h->State=HAL_DMA_STATE_READY;return HAL_OK;
}
HAL_StatusTypeDef HAL_DMA_DeInit(DMA_HandleTypeDef *h){dma_deinits++;h->Instance->CCR=0;h->State=HAL_DMA_STATE_RESET;return HAL_OK;}
void HAL_DMA_IRQHandler(DMA_HandleTypeDef *h){if(!h || !h->Parent)__builtin_trap();dma_irqs++;
#ifdef HX_BSP_INTEGRATION
    extern void model_bsp_dma_irq(DMA_HandleTypeDef *);model_bsp_dma_irq(h);
#endif
}
static int port_index(GPIO_TypeDef *p){return p==GPIOA?0:p==GPIOB?1:p==GPIOC?2:-1;}
void HAL_GPIO_Init(GPIO_TypeDef *p,const GPIO_InitTypeDef *g)
{int index=port_index(p);if(index<0)__builtin_trap();for(int i=0;i<16;i++)if(g->Pin&(1u<<i))gpio_af[index][i]=g->Alternate;}
void HAL_GPIO_DeInit(GPIO_TypeDef *p,uint32_t mask)
{int index=port_index(p);if(index<0)__builtin_trap();for(int i=0;i<16;i++)if(mask&(1u<<i))gpio_af[index][i]=0;}
void HAL_GPIO_EXTI_IRQHandler(uint16_t mask){if(pending_exti&mask){pending_exti&=~mask;HAL_GPIO_EXTI_Callback(mask);}}
#ifndef HX_BSP_INTEGRATION
void hex_stm32_gpio_exti(uint16_t mask){exti_mask|=mask;}
int hex_port_init(const HxPortConfig *c){if(ready || c!=&hex_board_devices_config)return HX_BUSY;ready=1;return 0;}
int hex_port_deinit(void){if(!ready)return HX_ARGUMENT;ready=0;return 0;}
int32_t hex_gpio_count(void){return ready?256:HX_ARGUMENT;}
#endif
HAL_StatusTypeDef HAL_SPI_Init(SPI_HandleTypeDef *h){HAL_SPI_MspInit(h);h->State=HAL_SPI_STATE_READY;return HAL_OK;}
HAL_StatusTypeDef HAL_SPI_DeInit(SPI_HandleTypeDef *h){HAL_SPI_MspDeInit(h);h->State=HAL_SPI_STATE_RESET;return HAL_OK;}
HAL_StatusTypeDef HAL_I2C_Init(I2C_HandleTypeDef *h){HAL_I2C_MspInit(h);h->State=HAL_I2C_STATE_READY;return HAL_OK;}
HAL_StatusTypeDef HAL_I2C_DeInit(I2C_HandleTypeDef *h){HAL_I2C_MspDeInit(h);h->State=HAL_I2C_STATE_RESET;return HAL_OK;}
void HAL_SPI_IRQHandler(SPI_HandleTypeDef *h){(void)h;spi_irqs++;}
void HAL_I2C_EV_IRQHandler(I2C_HandleTypeDef *h){(void)h;i2c_events++;}
void HAL_I2C_ER_IRQHandler(I2C_HandleTypeDef *h){(void)h;i2c_errors++;}
#ifndef HX_BSP_INTEGRATION
static int open_peripherals(void)
{
    SPI_HandleTypeDef *spi=hex_board_devices_config.spi[0].instance;
    I2C_HandleTypeDef *i2c=hex_board_devices_config.i2c[0].instance;
    if(spi->Instance!=SPI1 || spi->Init.CRCPolynomial!=7 || i2c->Instance!=I2C1 || i2c->Init.Timing!=0x00303D5B)return 1;
    if(HAL_SPI_Init(spi)!=HAL_OK || HAL_I2C_Init(i2c)!=HAL_OK)return 2;
    if(spi->hdmatx->Instance!=DMA1_Channel3 || spi->hdmarx->Instance!=DMA1_Channel2 || i2c->hdmatx->Instance!=DMA1_Channel1 || i2c->hdmarx->Instance!=DMA1_Channel4)return 3;
    if(spi->hdmatx->Init.Request!=DMA_REQUEST_SPI1_TX || spi->hdmarx->Init.Request!=DMA_REQUEST_SPI1_RX || i2c->hdmatx->Init.Request!=DMA_REQUEST_I2C1_TX || i2c->hdmarx->Init.Request!=DMA_REQUEST_I2C1_RX)return 4;
    if(gpio_af[1][3]!=GPIO_AF5_SPI1 || gpio_af[1][4]!=GPIO_AF5_SPI1 || gpio_af[1][5]!=GPIO_AF5_SPI1 || gpio_af[1][8]!=GPIO_AF4_I2C1 || gpio_af[1][9]!=GPIO_AF4_I2C1)return 5;
    return 0;
}
int test_routes(void)
{
    if(hex_board_spi_slot(1)!=0 || hex_board_i2c_slot(1)!=0 || hex_board_spi_slot(0)!=-1 || hex_board_i2c_slot(2)!=-1)return 9;
    if(hex_board_init() || init_calls!=1 || dma_inits!=4)return 1;
    if(hex_board_init()!=HX_BUSY || init_calls!=1)return 2;
    if(hex_board_devices_config.spi[1].sck!=-1 || hex_board_devices_config.i2c[1].sda!=-1 || hex_board_devices_config.spi[0].sck!=19 || hex_board_devices_config.spi[0].mosi!=21 || hex_board_devices_config.spi[0].miso!=20 || hex_board_devices_config.i2c[0].sda!=25 || hex_board_devices_config.i2c[0].scl!=24)return 3;
    int status=open_peripherals();if(status)return 10+status;
    if(!(PWR->CR3&PWR_CR3_UCPD_DBDIS))return 4;
    DMA1_Channel1_IRQHandler();DMA1_Channel2_IRQHandler();DMA1_Channel3_IRQHandler();DMA1_Channel4_IRQHandler();SPI1_IRQHandler();I2C1_EV_IRQHandler();I2C1_ER_IRQHandler();
    pending_exti=GPIO_PIN_13;EXTI15_10_IRQHandler();
    if(dma_irqs!=4 || spi_irqs!=1 || i2c_events!=1 || i2c_errors!=1 || exti_mask!=GPIO_PIN_13)return 5;
    if(hex_board_deinit() || dma_deinits!=4)return 6;
    for(int i=0;i<256;i++)if(enabled[i])return 7;
    DMA1_Channel2_IRQHandler();SPI1_IRQHandler();I2C1_EV_IRQHandler();
    if(dma_irqs!=4 || spi_irqs!=1 || i2c_events!=1)return 8;
    return 0;
}
int test_clock_failure(void){fail_clock=1;if(hex_board_init()!=HX_IO || dma_inits || ready)return 1;return hex_board_init()==HX_CLEANUP && init_calls==1?0:2;}
int test_dma_failure(void){fail_dma=2;if(hex_board_init()!=HX_IO || dma_deinits!=2 || ready || (DMA1_Channel2->CCR&DMA_CCR_EN))return 1;return hex_board_init()==HX_CLEANUP?0:2;}
int test_already_owned(void){ready=1;return hex_board_init()==HX_BUSY && init_calls==0?0:1;}
int test_delay(void)
{
    if(hex_board_init())return 1;
    if(hex_stm32_delay_us(-1,0)!=HX_ARGUMENT || hex_stm32_delay_us(0,0))return 2;
    __disable_irq();int status=hex_stm32_delay_us(1,0);__enable_irq();if(status!=HX_ARGUMENT)return 3;
    uint32_t before=model_dwt_reads;if(hex_stm32_delay_us(17,1) || model_dwt_reads-before<17)return 4;
    DWT->CTRL&=~DWT_CTRL_CYCCNTENA_Msk;return hex_stm32_delay_us(1,0)==HX_UNSUPPORTED?0:5;
}
int test_long_delay(void){if(hex_board_init())return 1;return hex_stm32_delay_us(INT_MAX,0)==0 && model_dwt_reads>=4294?0:2;}
#endif
