/* Deterministic SDK double for the C# integration workload. IRQ vectors are
   ordinary C calls here; this is not an emulator of IRQ timing or HAL bodies. */
#include "nilframework_stm32_hal.h"
#include <string.h>
static uint32_t now;
static uint16_t levels[3];
typedef struct {SPI_HandleTypeDef *handle;const uint8_t *tx;uint8_t *rx;uint16_t count;uint32_t due;int active;} SpiJob;
typedef struct {I2C_HandleTypeDef *handle;uint8_t *data;uint16_t count;uint32_t due;int read,active;} I2cJob;
static SpiJob spi;static I2cJob i2c;
extern void DMA1_Channel1_IRQHandler(void),DMA1_Channel2_IRQHandler(void),DMA1_Channel3_IRQHandler(void),DMA1_Channel4_IRQHandler(void);
GPIO_PinState HAL_GPIO_ReadPin(const GPIO_TypeDef *p,uint16_t mask){int n=p==GPIOA?0:p==GPIOB?1:2;return levels[n]&mask?GPIO_PIN_SET:GPIO_PIN_RESET;}
void HAL_GPIO_WritePin(GPIO_TypeDef *p,uint16_t mask,GPIO_PinState value){int n=p==GPIOA?0:p==GPIOB?1:2;if(value==GPIO_PIN_SET)levels[n]|=mask;else levels[n]&=(uint16_t)~mask;}
void model_bsp_dma_irq(DMA_HandleTypeDef *h)
{
    if(spi.active && h->Parent==spi.handle){
        if(spi.rx)for(unsigned j=0;j<spi.count;j++)spi.rx[j]=spi.tx?spi.tx[j]:0xff;
        spi.handle->hdmatx->Instance->CCR&=~DMA_CCR_EN;spi.handle->hdmarx->Instance->CCR&=~DMA_CCR_EN;
        spi.handle->State=HAL_SPI_STATE_READY;spi.active=0;
    }
    if(i2c.active && h->Parent==i2c.handle){
        if(i2c.read)for(unsigned j=0;j<i2c.count;j++)i2c.data[j]=(uint8_t)(0x40+j);
        i2c.handle->hdmatx->Instance->CCR&=~DMA_CCR_EN;i2c.handle->hdmarx->Instance->CCR&=~DMA_CCR_EN;
        i2c.handle->State=HAL_I2C_STATE_READY;i2c.active=0;
    }
}
void model_bsp_advance(uint32_t tick)
{
    now=tick;
    if(spi.active && (int32_t)(now-spi.due)>=0){if(spi.rx)DMA1_Channel2_IRQHandler();else DMA1_Channel3_IRQHandler();}
    if(i2c.active && (int32_t)(now-i2c.due)>=0){if(i2c.read)DMA1_Channel4_IRQHandler();else DMA1_Channel1_IRQHandler();}
}
HAL_StatusTypeDef HAL_SPI_TransmitReceive_DMA(SPI_HandleTypeDef *h,const uint8_t *tx,uint8_t *rx,uint16_t count)
{if(spi.active)return HAL_BUSY;spi=(SpiJob){h,tx,rx,count,now+2,1};h->State=HAL_SPI_STATE_BUSY_TX_RX;h->ErrorCode=HAL_SPI_ERROR_NONE;h->hdmatx->Instance->CCR|=DMA_CCR_EN;h->hdmarx->Instance->CCR|=DMA_CCR_EN;return HAL_OK;}
HAL_StatusTypeDef HAL_SPI_Transmit_DMA(SPI_HandleTypeDef *h,const uint8_t *tx,uint16_t count)
{return HAL_SPI_TransmitReceive_DMA(h,tx,NULL,count);}
HAL_StatusTypeDef HAL_SPI_TransmitReceive(SPI_HandleTypeDef *h,const uint8_t *tx,uint8_t *rx,uint16_t count,uint32_t timeout)
{(void)timeout;for(unsigned j=0;j<count;j++)rx[j]=tx[j];h->State=HAL_SPI_STATE_READY;return HAL_OK;}
HAL_StatusTypeDef HAL_SPI_Transmit(SPI_HandleTypeDef *h,const uint8_t *tx,uint16_t count,uint32_t timeout)
{(void)tx;(void)count;(void)timeout;h->State=HAL_SPI_STATE_READY;return HAL_OK;}
HAL_StatusTypeDef HAL_SPI_Receive(SPI_HandleTypeDef *h,uint8_t *rx,uint16_t count,uint32_t timeout)
{(void)timeout;for(unsigned j=0;j<count;j++)rx[j]=0xff;h->State=HAL_SPI_STATE_READY;return HAL_OK;}
HAL_SPI_StateTypeDef HAL_SPI_GetState(const SPI_HandleTypeDef *h){return h->State;}
uint32_t HAL_SPI_GetError(const SPI_HandleTypeDef *h){return h->ErrorCode;}
HAL_StatusTypeDef HAL_SPI_Abort(SPI_HandleTypeDef *h){spi.active=0;h->hdmatx->Instance->CCR&=~DMA_CCR_EN;h->hdmarx->Instance->CCR&=~DMA_CCR_EN;h->State=HAL_SPI_STATE_READY;return HAL_OK;}
HAL_StatusTypeDef HAL_DMA_Abort(DMA_HandleTypeDef *h){h->Instance->CCR&=~DMA_CCR_EN;h->State=HAL_DMA_STATE_READY;return HAL_OK;}
static HAL_StatusTypeDef i2c_start(I2C_HandleTypeDef *h,uint8_t *data,uint16_t count,int read)
{if(i2c.active)return HAL_BUSY;i2c=(I2cJob){h,data,count,now+2,read,1};h->State=read?HAL_I2C_STATE_BUSY_RX:HAL_I2C_STATE_BUSY_TX;h->ErrorCode=HAL_I2C_ERROR_NONE;(read?h->hdmarx:h->hdmatx)->Instance->CCR|=DMA_CCR_EN;return HAL_OK;}
HAL_StatusTypeDef HAL_I2C_Master_Seq_Transmit_DMA(I2C_HandleTypeDef *h,uint16_t address,uint8_t *data,uint16_t count,uint32_t options)
{(void)address;(void)options;return i2c_start(h,(uint8_t *)data,count,0);}
HAL_StatusTypeDef HAL_I2C_Master_Seq_Receive_DMA(I2C_HandleTypeDef *h,uint16_t address,uint8_t *data,uint16_t count,uint32_t options)
{(void)address;(void)options;return i2c_start(h,data,count,1);}
HAL_StatusTypeDef HAL_I2C_Master_Transmit_DMA(I2C_HandleTypeDef *h,uint16_t address,uint8_t *data,uint16_t count)
{return HAL_I2C_Master_Seq_Transmit_DMA(h,address,data,count,0);}
HAL_StatusTypeDef HAL_I2C_Master_Receive_DMA(I2C_HandleTypeDef *h,uint16_t address,uint8_t *data,uint16_t count)
{return HAL_I2C_Master_Seq_Receive_DMA(h,address,data,count,0);}
HAL_StatusTypeDef HAL_I2C_Master_Transmit(I2C_HandleTypeDef *h,uint16_t address,uint8_t *data,uint16_t count,uint32_t timeout)
{(void)address;(void)data;(void)count;(void)timeout;h->State=HAL_I2C_STATE_READY;return HAL_OK;}
HAL_StatusTypeDef HAL_I2C_Master_Receive(I2C_HandleTypeDef *h,uint16_t address,uint8_t *data,uint16_t count,uint32_t timeout)
{(void)address;(void)timeout;for(unsigned j=0;j<count;j++)data[j]=(uint8_t)(0x40+j);h->State=HAL_I2C_STATE_READY;return HAL_OK;}
HAL_StatusTypeDef HAL_I2C_Master_Seq_Transmit_IT(I2C_HandleTypeDef *h,uint16_t address,uint8_t *data,uint16_t count,uint32_t options)
{(void)options;return HAL_I2C_Master_Transmit(h,address,data,count,100);}
HAL_StatusTypeDef HAL_I2C_Master_Seq_Receive_IT(I2C_HandleTypeDef *h,uint16_t address,uint8_t *data,uint16_t count,uint32_t options)
{(void)options;return HAL_I2C_Master_Receive(h,address,data,count,100);}
HAL_I2C_StateTypeDef HAL_I2C_GetState(const I2C_HandleTypeDef *h){return h->State;}
uint32_t HAL_I2C_GetError(const I2C_HandleTypeDef *h){return h->ErrorCode;}
