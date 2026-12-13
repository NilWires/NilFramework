/* Real vendor types, deterministic SDK bodies. MMIO is a register sink, not
 * an STM32 emulator. IRQ vectors are the generated production board vectors. */
#include "nilframework_stm32_hal.h"
#include "board_config.h"
#include <string.h>
#define OBSERVED __attribute__((section(".model_evidence")))
uint32_t SystemCoreClock=FIXTURE_CLOCK_HZ;
static uint32_t tick OBSERVED;
int model_hold_dma OBSERVED,model_fail_stop OBSERVED,model_fail_abort OBSERVED;
int model_dma_callbacks OBSERVED,model_i2c_restarts OBSERVED;
int model_init_fault OBSERVED,model_dma_units OBSERVED,model_adc_units OBSERVED;
int model_i2c_sda_stuck OBSERVED,model_i2c_scl_stuck OBSERVED;
int model_i2c_clear_clocks OBSERVED,model_i2c_release_after OBSERVED;
int model_i2c_high_bits OBSERVED;
static uint16_t levels[11] OBSERVED;
static uint32_t pin_modes[11][16] OBSERVED,pin_afs[11][16] OBSERVED;
volatile uint8_t model_uart_bytes[1024] OBSERVED;
volatile uint32_t model_uart_count OBSERVED,model_uart_read OBSERVED;
volatile uintptr_t model_uart_tx_register OBSERVED;
static UART_HandleTypeDef *uart OBSERVED;
static uint8_t *uart_rx OBSERVED;
extern void model_spi_irq(void),model_i2c_irq(void),model_uart_irq(void),model_gpio_irq(void);
#if defined(NILFRAMEWORK_STM32_G0)||defined(NILFRAMEWORK_STM32_G4)
#define DMAREG(h) ((h)->Instance->CCR)
#define DMAEN DMA_CCR_EN
static void dma_begin(DMA_HandleTypeDef *h,uint16_t count){h->State=HAL_DMA_STATE_BUSY;h->Instance->CNDTR=count;}
static void dma_finish(DMA_HandleTypeDef *h){h->State=HAL_DMA_STATE_READY;h->Instance->CNDTR=0;/* Channel EN stays set on normal completion. */}
#else
#define DMAREG(h) (((DMA_Stream_TypeDef *)(h)->Instance)->CR)
#define DMAEN DMA_SxCR_EN
static void dma_begin(DMA_HandleTypeDef *h,uint16_t count){(void)count;h->State=HAL_DMA_STATE_BUSY;}
static void dma_finish(DMA_HandleTypeDef *h){h->State=HAL_DMA_STATE_READY;DMAREG(h)=0;}
#endif
typedef struct {SPI_HandleTypeDef *h;const uint8_t *tx;uint8_t *rx;uint16_t n;int active;uint32_t due;} SpiJob;
typedef struct {I2C_HandleTypeDef *h;uint8_t *data;uint16_t n;int read,active;uint32_t due;} I2cJob;
static SpiJob spi OBSERVED;
static I2cJob i2c OBSERVED;
static int port(GPIO_TypeDef *p){for(int i=0;i<16;i++)if(hex_board_devices_config.ports[i]==p)return i;return 0;}
HAL_StatusTypeDef HAL_Init(void){return HAL_OK;}
void HAL_IncTick(void){tick++;}
static int in_tick OBSERVED;
uint32_t HAL_GetTick(void){
 tick++;if(in_tick)return tick;in_tick=1;
 if(!model_hold_dma){if(spi.active && tick>=spi.due)model_spi_irq();if(i2c.active && tick>=i2c.due)model_i2c_irq();}
 if(uart && uart_rx && model_uart_read<model_uart_count)model_uart_irq();
 in_tick=0;return tick;
}
void HAL_Delay(uint32_t ms){while(ms--)HAL_GetTick();}
HAL_StatusTypeDef HAL_RCC_OscConfig(
#if !defined(NILFRAMEWORK_STM32_F4)
const
#endif
RCC_OscInitTypeDef *p){return p->PLL.PLLState==RCC_PLL_NONE && p->HSIState==RCC_HSI_ON?HAL_OK:HAL_ERROR;}
HAL_StatusTypeDef HAL_RCC_ClockConfig(
#if !defined(NILFRAMEWORK_STM32_F4)
const
#endif
RCC_ClkInitTypeDef *p,uint32_t latency){(void)latency;return p->SYSCLKSource==RCC_SYSCLKSOURCE_HSI?HAL_OK:HAL_ERROR;}
uint32_t HAL_RCC_GetPCLK2Freq(void){return SystemCoreClock;}
HAL_StatusTypeDef HAL_RCCEx_PeriphCLKConfig(
#if defined(NILFRAMEWORK_STM32_G0)||defined(NILFRAMEWORK_STM32_G4)
const
#endif
RCC_PeriphCLKInitTypeDef *p){return p->PeriphClockSelection?HAL_OK:HAL_ERROR;}
#if defined(NILFRAMEWORK_STM32_G4)
void HAL_PWREx_DisableUCPDDeadBattery(void){}
#endif
void HAL_NVIC_EnableIRQ(IRQn_Type irq){(void)irq;}
void HAL_NVIC_DisableIRQ(IRQn_Type irq){(void)irq;}
void HAL_NVIC_ClearPendingIRQ(IRQn_Type irq){(void)irq;}
void HAL_NVIC_SetPriority(IRQn_Type irq,uint32_t priority,uint32_t sub){(void)irq;(void)priority;(void)sub;}
void HAL_GPIO_Init(GPIO_TypeDef *p,
#if !defined(NILFRAMEWORK_STM32_F4)
const
#endif
GPIO_InitTypeDef *c){for(int b=0;b<16;b++)if(c->Pin&(1u<<b)){pin_modes[port(p)][b]=c->Mode;pin_afs[port(p)][b]=c->Alternate;
#if defined(NILFRAMEWORK_STM32_G0)||defined(NILFRAMEWORK_STM32_G4)
 if(c->Mode==GPIO_MODE_AF_OD && c->Pull==GPIO_PULLUP)levels[port(p)]|=1u<<b;
#endif
}}
void HAL_GPIO_DeInit(GPIO_TypeDef *p,uint32_t mask){for(int b=0;b<16;b++)if(mask&(1u<<b)){pin_modes[port(p)][b]=pin_afs[port(p)][b]=0;}}
GPIO_PinState HAL_GPIO_ReadPin(
#if !defined(NILFRAMEWORK_STM32_F4)
const
#endif
GPIO_TypeDef *p,uint16_t mask){
 int sda=hex_board_devices_config.i2c[0].sda,scl=hex_board_devices_config.i2c[0].scl;
 if(model_i2c_sda_stuck && p==hex_board_devices_config.ports[sda/16] && (mask&(1u<<(sda%16))))return (model_i2c_high_bits&(1u<<model_i2c_clear_clocks))?GPIO_PIN_SET:GPIO_PIN_RESET;
 if(model_i2c_scl_stuck && p==hex_board_devices_config.ports[scl/16] && (mask&(1u<<(scl%16))))return GPIO_PIN_RESET;
 return levels[port((GPIO_TypeDef *)p)]&mask?GPIO_PIN_SET:GPIO_PIN_RESET;
}
void HAL_GPIO_WritePin(GPIO_TypeDef *p,uint16_t mask,GPIO_PinState value){
 int scl=hex_board_devices_config.i2c[0].scl;uint16_t cm=1u<<(scl%16);int before=(levels[port(p)]&cm)!=0;
 if(value)levels[port(p)]|=mask;else levels[port(p)]&=~mask;
 if(model_i2c_sda_stuck && p==hex_board_devices_config.ports[scl/16] && (mask&cm) && !before && value && pin_modes[port(p)][scl%16]==GPIO_MODE_OUTPUT_OD){
  model_i2c_clear_clocks++;if(model_i2c_release_after>0 && model_i2c_clear_clocks>=model_i2c_release_after)model_i2c_sda_stuck=0;
 }
}
void model_edge(int value){GPIO_TypeDef *p=hex_board_devices_config.ports[FIXTURE_INPUT/16];HAL_GPIO_WritePin(p,1u<<(FIXTURE_INPUT%16),value?GPIO_PIN_SET:GPIO_PIN_RESET);model_gpio_irq();}
void HAL_GPIO_EXTI_IRQHandler(uint16_t mask){
#if defined(NILFRAMEWORK_STM32_G0)
 if(HAL_GPIO_ReadPin(hex_board_devices_config.ports[FIXTURE_INPUT/16],mask))HAL_GPIO_EXTI_Rising_Callback(mask);else HAL_GPIO_EXTI_Falling_Callback(mask);
#else
 HAL_GPIO_EXTI_Callback(mask);
#endif
}
HAL_StatusTypeDef HAL_DMA_Init(DMA_HandleTypeDef *h){model_dma_units++;DMAREG(h)=0;h->State=HAL_DMA_STATE_READY;if(model_init_fault && !--model_init_fault)return HAL_ERROR;return HAL_OK;}
HAL_StatusTypeDef HAL_DMA_DeInit(DMA_HandleTypeDef *h){model_dma_units--;DMAREG(h)=0;h->State=HAL_DMA_STATE_RESET;return HAL_OK;}
HAL_StatusTypeDef HAL_DMA_Abort(DMA_HandleTypeDef *h){if(model_fail_abort)return HAL_ERROR;DMAREG(h)=0;h->State=HAL_DMA_STATE_READY;return HAL_OK;}
void HAL_DMA_IRQHandler(DMA_HandleTypeDef *h){
 if(spi.active && h->Parent==spi.h){for(int j=0;j<spi.n;j++)if(spi.rx)spi.rx[j]=spi.tx?spi.tx[j]:255;dma_finish(spi.h->hdmatx);dma_finish(spi.h->hdmarx);spi.h->State=HAL_SPI_STATE_READY;spi.active=0;model_dma_callbacks++;}
 if(i2c.active && h->Parent==i2c.h){if(i2c.read)for(int j=0;j<i2c.n;j++)i2c.data[j]=0x40+j;dma_finish(i2c.h->hdmatx);dma_finish(i2c.h->hdmarx);i2c.h->State=HAL_I2C_STATE_READY;i2c.active=0;model_dma_callbacks++;}
}
static int routed(int pin,uint32_t mode,uint32_t af){return pin_modes[pin/16][pin%16]==mode && pin_afs[pin/16][pin%16]==af;}
HAL_StatusTypeDef HAL_SPI_Init(SPI_HandleTypeDef *h){HAL_SPI_MspInit(h);const HxSpiBus *b=&hex_board_devices_config.spi[0];if(!routed(b->sck,GPIO_MODE_AF_PP,FIXTURE_SPI_AF)||!routed(b->mosi,GPIO_MODE_AF_PP,FIXTURE_SPI_AF)||!routed(b->miso,GPIO_MODE_AF_PP,FIXTURE_SPI_AF))return HAL_ERROR;h->State=HAL_SPI_STATE_READY;h->ErrorCode=0;return HAL_OK;}
HAL_StatusTypeDef HAL_SPI_DeInit(SPI_HandleTypeDef *h){HAL_SPI_MspDeInit(h);h->State=HAL_SPI_STATE_RESET;return HAL_OK;}
HAL_StatusTypeDef HAL_SPI_TransmitReceive(SPI_HandleTypeDef *h,const uint8_t *tx,uint8_t *rx,uint16_t n,uint32_t timeout){(void)h;(void)timeout;for(int j=0;j<n;j++)rx[j]=tx[j];return HAL_OK;}
HAL_StatusTypeDef HAL_SPI_Transmit(SPI_HandleTypeDef *h,const uint8_t *tx,uint16_t n,uint32_t timeout){(void)h;(void)tx;(void)n;(void)timeout;return HAL_OK;}
HAL_StatusTypeDef HAL_SPI_TransmitReceive_DMA(SPI_HandleTypeDef *h,const uint8_t *tx,uint8_t *rx,uint16_t n){
#if defined(NILFRAMEWORK_STM32_H7)
 if(((uintptr_t)tx&31) || ((uintptr_t)rx&31))return HAL_ERROR;
#endif
 if(spi.active)return HAL_BUSY;spi=(SpiJob){h,tx,rx,n,1,tick+2};h->State=HAL_SPI_STATE_BUSY_TX_RX;dma_begin(h->hdmatx,n);DMAREG(h->hdmatx)|=DMAEN;if(rx){dma_begin(h->hdmarx,n);DMAREG(h->hdmarx)|=DMAEN;}return HAL_OK;}
HAL_StatusTypeDef HAL_SPI_Transmit_DMA(SPI_HandleTypeDef *h,const uint8_t *tx,uint16_t n){return HAL_SPI_TransmitReceive_DMA(h,tx,NULL,n);}
HAL_StatusTypeDef HAL_SPI_Abort(SPI_HandleTypeDef *h){if(model_fail_abort)return HAL_ERROR;spi.active=0;DMAREG(h->hdmatx)=DMAREG(h->hdmarx)=0;h->State=HAL_SPI_STATE_READY;return HAL_OK;}
HAL_SPI_StateTypeDef HAL_SPI_GetState(const SPI_HandleTypeDef *h){return h->State;}
uint32_t HAL_SPI_GetError(const SPI_HandleTypeDef *h){return h->ErrorCode;}
void HAL_SPI_IRQHandler(SPI_HandleTypeDef *h){(void)h;}
HAL_StatusTypeDef HAL_I2C_Init(I2C_HandleTypeDef *h){HAL_I2C_MspInit(h);const HxI2cBus *b=&hex_board_devices_config.i2c[0];if(!routed(b->sda,GPIO_MODE_AF_OD,FIXTURE_I2C_AF)||!routed(b->scl,GPIO_MODE_AF_OD,FIXTURE_I2C_AF))return HAL_ERROR;h->State=HAL_I2C_STATE_READY;h->ErrorCode=0;return HAL_OK;}
HAL_StatusTypeDef HAL_I2C_DeInit(I2C_HandleTypeDef *h){HAL_I2C_MspDeInit(h);i2c.active=0;h->State=HAL_I2C_STATE_RESET;return HAL_OK;}
HAL_StatusTypeDef HAL_I2C_Master_Transmit(I2C_HandleTypeDef *h,uint16_t address,uint8_t *data,uint16_t n,uint32_t timeout){(void)address;(void)data;(void)n;(void)timeout;h->State=HAL_I2C_STATE_READY;return HAL_OK;}
HAL_StatusTypeDef HAL_I2C_Master_Receive(I2C_HandleTypeDef *h,uint16_t address,uint8_t *data,uint16_t n,uint32_t timeout){(void)address;(void)timeout;for(int j=0;j<n;j++)data[j]=0x40+j;h->State=HAL_I2C_STATE_READY;return HAL_OK;}
HAL_StatusTypeDef HAL_I2C_Master_Seq_Transmit_IT(I2C_HandleTypeDef *h,uint16_t address,uint8_t *data,uint16_t n,uint32_t options){if(options==I2C_FIRST_FRAME)model_i2c_restarts++;return HAL_I2C_Master_Transmit(h,address,data,n,100);}
HAL_StatusTypeDef HAL_I2C_Master_Seq_Receive_IT(I2C_HandleTypeDef *h,uint16_t address,uint8_t *data,uint16_t n,uint32_t options){(void)options;return HAL_I2C_Master_Receive(h,address,data,n,100);}
static HAL_StatusTypeDef start_i2c(I2C_HandleTypeDef *h,uint8_t *data,uint16_t n,int read){if(i2c.active)return HAL_BUSY;i2c=(I2cJob){h,data,n,read,1,tick+2};h->State=read?HAL_I2C_STATE_BUSY_RX:HAL_I2C_STATE_BUSY_TX;dma_begin(read?h->hdmarx:h->hdmatx,n);DMAREG(read?h->hdmarx:h->hdmatx)|=DMAEN;return HAL_OK;}
HAL_StatusTypeDef HAL_I2C_Master_Seq_Transmit_DMA(I2C_HandleTypeDef *h,uint16_t address,uint8_t *data,uint16_t n,uint32_t options){(void)address;if(options==I2C_FIRST_FRAME)model_i2c_restarts++;return start_i2c(h,data,n,0);}
HAL_StatusTypeDef HAL_I2C_Master_Seq_Receive_DMA(I2C_HandleTypeDef *h,uint16_t address,uint8_t *data,uint16_t n,uint32_t options){(void)address;(void)options;return start_i2c(h,data,n,1);}
HAL_StatusTypeDef HAL_I2C_Master_Transmit_DMA(I2C_HandleTypeDef *h,uint16_t address,uint8_t *data,uint16_t n){return HAL_I2C_Master_Seq_Transmit_DMA(h,address,data,n,0);}
HAL_StatusTypeDef HAL_I2C_Master_Receive_DMA(I2C_HandleTypeDef *h,uint16_t address,uint8_t *data,uint16_t n){return HAL_I2C_Master_Seq_Receive_DMA(h,address,data,n,0);}
HAL_I2C_StateTypeDef HAL_I2C_GetState(
#if !defined(NILFRAMEWORK_STM32_F4)
const
#endif
I2C_HandleTypeDef *h){return h->State;}
uint32_t HAL_I2C_GetError(
#if !defined(NILFRAMEWORK_STM32_F4)
const
#endif
I2C_HandleTypeDef *h){return h->ErrorCode;}
void HAL_I2C_EV_IRQHandler(I2C_HandleTypeDef *h){(void)h;}void HAL_I2C_ER_IRQHandler(I2C_HandleTypeDef *h){(void)h;}
HAL_StatusTypeDef HAL_ADC_Init(ADC_HandleTypeDef *h){model_adc_units++;HAL_ADC_MspInit(h);return HAL_OK;}
HAL_StatusTypeDef HAL_ADC_DeInit(ADC_HandleTypeDef *h){(void)h;model_adc_units--;return HAL_OK;}
#if defined(NILFRAMEWORK_STM32_G0)
HAL_StatusTypeDef HAL_ADCEx_Calibration_Start(ADC_HandleTypeDef *h){(void)h;return HAL_OK;}
#elif defined(NILFRAMEWORK_STM32_G4)
HAL_StatusTypeDef HAL_ADCEx_Calibration_Start(ADC_HandleTypeDef *h,uint32_t mode){(void)h;(void)mode;return HAL_OK;}
#elif defined(NILFRAMEWORK_STM32_H7)
HAL_StatusTypeDef HAL_ADCEx_Calibration_Start(ADC_HandleTypeDef *h,uint32_t calibration,uint32_t mode){(void)h;(void)mode;(void)calibration;return HAL_OK;}
#endif
HAL_StatusTypeDef HAL_ADC_ConfigChannel(ADC_HandleTypeDef *h,
#if defined(NILFRAMEWORK_STM32_G0)||defined(NILFRAMEWORK_STM32_G4)
 const
#endif
 ADC_ChannelConfTypeDef *c){(void)h;return c->Channel==FIXTURE_ADC_CHANNEL && pin_modes[FIXTURE_ADC_PIN/16][FIXTURE_ADC_PIN%16]==GPIO_MODE_ANALOG?HAL_OK:HAL_ERROR;}
HAL_StatusTypeDef HAL_ADC_Start(ADC_HandleTypeDef *h){(void)h;return HAL_OK;}
HAL_StatusTypeDef HAL_ADC_Stop(ADC_HandleTypeDef *h){(void)h;return model_fail_stop?HAL_ERROR:HAL_OK;}
HAL_StatusTypeDef HAL_ADC_PollForConversion(ADC_HandleTypeDef *h,uint32_t ms){(void)h;(void)ms;return HAL_OK;}
uint32_t HAL_ADC_GetValue(
#if HX_STM32_MODERN
const
#endif
ADC_HandleTypeDef *h){(void)h;return 2048;}
HAL_StatusTypeDef HAL_TIM_PWM_Init(TIM_HandleTypeDef *h){HAL_TIM_PWM_MspInit(h);h->State=HAL_TIM_STATE_READY;return HAL_OK;}
HAL_StatusTypeDef HAL_TIM_PWM_DeInit(TIM_HandleTypeDef *h){h->State=HAL_TIM_STATE_RESET;return HAL_OK;}
HAL_StatusTypeDef HAL_TIM_PWM_ConfigChannel(TIM_HandleTypeDef *h,const TIM_OC_InitTypeDef *c,uint32_t channel){(void)h;(void)c;(void)channel;return HAL_OK;}
HAL_StatusTypeDef HAL_TIM_PWM_Start(TIM_HandleTypeDef *h,uint32_t channel){(void)h;(void)channel;return routed(FIXTURE_PWM_PIN,GPIO_MODE_AF_PP,FIXTURE_PWM_AF)?HAL_OK:HAL_ERROR;}
HAL_StatusTypeDef HAL_TIM_PWM_Stop(TIM_HandleTypeDef *h,uint32_t channel){(void)h;(void)channel;return model_fail_stop?HAL_ERROR:HAL_OK;}
HAL_StatusTypeDef HAL_UART_Init(UART_HandleTypeDef *h){HAL_UART_MspInit(h);uart=h;h->gState=h->RxState=HAL_UART_STATE_READY;
#if HX_STM32_MODERN
 h->Instance->ISR=UART_FLAG_TXE|UART_FLAG_TC;model_uart_tx_register=(uintptr_t)&h->Instance->TDR;
#else
 h->Instance->SR=UART_FLAG_TXE|UART_FLAG_TC;model_uart_tx_register=(uintptr_t)&h->Instance->DR;
#endif
 return HAL_OK;}
HAL_StatusTypeDef HAL_UART_DeInit(UART_HandleTypeDef *h){HAL_UART_MspDeInit(h);uart=NULL;uart_rx=NULL;return HAL_OK;}
HAL_StatusTypeDef HAL_UART_Abort(UART_HandleTypeDef *h){(void)h;if(model_fail_abort)return HAL_ERROR;uart_rx=NULL;return HAL_OK;}
HAL_StatusTypeDef HAL_UART_AbortReceive(UART_HandleTypeDef *h){(void)h;uart_rx=NULL;return HAL_OK;}
HAL_StatusTypeDef HAL_UART_Receive_IT(UART_HandleTypeDef *h,uint8_t *data,uint16_t n){(void)n;uart_rx=data;h->RxState=HAL_UART_STATE_BUSY_RX;return HAL_OK;}
uint32_t HAL_UART_GetError(const UART_HandleTypeDef *h){return h->ErrorCode;}
void HAL_UART_IRQHandler(UART_HandleTypeDef *h){if(uart_rx && model_uart_read<model_uart_count){*uart_rx=model_uart_bytes[model_uart_read++ % sizeof(model_uart_bytes)];uart_rx=NULL;h->RxState=HAL_UART_STATE_READY;HAL_UART_RxCpltCallback(h);}}
