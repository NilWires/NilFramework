#ifndef HX_SDK_MODEL_H
#define HX_SDK_MODEL_H
#include <stddef.h>
#include <stdint.h>
extern int calls, fail_next, repeated, cs_level, wire_address, spi_bits,
    spi_order;
extern int fail_call1, fail_value1, fail_call2, fail_value2, hold_sequence;
extern uint8_t first_wire_byte;
int model_result(void);
typedef int esp_err_t;
#define ESP_OK 0
#define ESP_ERR_TIMEOUT 0x107
#define ESP_ERR_INVALID_RESPONSE 0x108
#define ESP_ERR_INVALID_STATE 0x103
#define GPIO_INTR_POSEDGE 1
#define GPIO_INTR_NEGEDGE 2
#define GPIO_INTR_ANYEDGE 3
typedef int portMUX_TYPE;
#define portMUX_INITIALIZER_UNLOCKED 0
#define portENTER_CRITICAL(p) ((void)(p))
#define portEXIT_CRITICAL(p) ((void)(p))
#define portENTER_CRITICAL_ISR(p) ((void)(p))
#define portEXIT_CRITICAL_ISR(p) ((void)(p))
#define pdPASS 1
#define tskIDLE_PRIORITY 0
#define taskYIELD() ((void)0)
#define configTICK_RATE_HZ 1000
void vTaskDelay(uint32_t);
int xPortInIsrContext(void);
uint32_t __get_IPSR(void);
void HAL_Delay(uint32_t);
unsigned uxTaskPriorityGet(void *);
int xTaskCreate(void (*)(void *), const char *, uint32_t, void *, unsigned,
                void *);
void vTaskDelete(void *);
int gpio_install_isr_service(int);
int gpio_isr_handler_add(int, void (*)(void *), void *);
int gpio_isr_handler_remove(int);
int gpio_set_intr_type(int, int);
int gpio_intr_enable(int);
int gpio_intr_disable(int);
#define GPIO_IS_VALID_GPIO(p) ((p) >= 0 && (p) < 40)
#define GPIO_IS_VALID_OUTPUT_GPIO(p) ((p) >= 0 && (p) < 34)
#define GPIO_MODE_INPUT 1
#define GPIO_MODE_INPUT_OUTPUT 3
#define GPIO_MODE_INPUT_OUTPUT_OD 7
#define GPIO_PULLUP_ENABLE 1
#define GPIO_PULLUP_DISABLE 0
#define GPIO_PULLDOWN_ENABLE 1
#define GPIO_PULLDOWN_DISABLE 0
#define GPIO_INTR_DISABLE 0
typedef struct {
  uint64_t pin_bit_mask;
  int mode, pull_up_en, pull_down_en, intr_type;
} gpio_config_t;
int gpio_config(const gpio_config_t *);
int gpio_reset_pin(int);
int gpio_get_level(int);
int gpio_set_level(int, int);
typedef int spi_host_device_t;
typedef void *spi_device_handle_t;
#define SPI_DMA_DISABLED 0
#define SPI_DMA_CH_AUTO 3
#define SPI_DEVICE_BIT_LSBFIRST 3
#define SPI_DEVICE_POSITIVE_CS 4
typedef struct {
  int sclk_io_num, mosi_io_num, miso_io_num, quadwp_io_num, quadhd_io_num,
      data4_io_num, data5_io_num, data6_io_num, data7_io_num, max_transfer_sz;
} spi_bus_config_t;
typedef struct {
  int clock_speed_hz;
  uint8_t mode;
  int spics_io_num, queue_size;
  uint32_t flags;
} spi_device_interface_config_t;
typedef struct {
  size_t length, rxlength;
  const void *tx_buffer;
  void *rx_buffer;
} spi_transaction_t;
int spi_bus_initialize(int, const spi_bus_config_t *, int);
int spi_bus_free(int);
int spi_bus_add_device(int, const spi_device_interface_config_t *, void **);
int spi_bus_remove_device(void *);
int spi_device_transmit(void *, spi_transaction_t *);
int spi_device_queue_trans(void *, spi_transaction_t *, uint32_t);
int spi_device_get_trans_result(void *, spi_transaction_t **, uint32_t);
typedef void *i2c_master_bus_handle_t;
typedef void *i2c_master_dev_handle_t;
#define I2C_CLK_SRC_DEFAULT 0
#define I2C_ADDR_BIT_LEN_7 0
typedef struct {
  int i2c_port, sda_io_num, scl_io_num, clk_source;
  uint8_t glitch_ignore_cnt;
} i2c_master_bus_config_t;
typedef struct {
  int dev_addr_length;
  uint16_t device_address;
  uint32_t scl_speed_hz;
} i2c_device_config_t;
int i2c_new_master_bus(const i2c_master_bus_config_t *, void **);
int i2c_del_master_bus(void *);
int i2c_master_bus_add_device(void *, const i2c_device_config_t *, void **);
int i2c_master_bus_rm_device(void *);
int i2c_master_transmit_receive(void *, const uint8_t *, size_t, uint8_t *,
                                size_t, int);
int i2c_master_transmit(void *, const uint8_t *, size_t, int);
int i2c_master_receive(void *, uint8_t *, size_t, int);
int64_t esp_timer_get_time(void);
void esp_rom_delay_us(uint32_t);
typedef enum { HAL_OK, HAL_ERROR, HAL_BUSY, HAL_TIMEOUT } HAL_StatusTypeDef;
typedef struct {
  int level;
} GPIO_TypeDef;
typedef int GPIO_PinState;
#define GPIO_PIN_SET 1
#define GPIO_PIN_RESET 0
#define GPIO_MODE_OUTPUT_PP 10
#define GPIO_MODE_OUTPUT_OD 11
#define GPIO_PULLUP 1
#define GPIO_PULLDOWN 2
#define GPIO_NOPULL 0
#define GPIO_SPEED_FREQ_LOW 0
typedef struct {
  uint32_t Pin, Mode, Pull, Speed, Alternate;
} GPIO_InitTypeDef;
void HAL_GPIO_Init(GPIO_TypeDef *, GPIO_InitTypeDef *);
void HAL_GPIO_DeInit(GPIO_TypeDef *, uint32_t);
int HAL_GPIO_ReadPin(GPIO_TypeDef *, uint16_t);
void HAL_GPIO_WritePin(GPIO_TypeDef *, uint16_t, int);
typedef struct {
  uint32_t Mode, Direction, DataSize, CLKPolarity, CLKPhase, NSS,
      BaudRatePrescaler, FirstBit, TIMode, CRCCalculation;
} SPI_InitTypeDef;
typedef struct {
  uint32_t CR;
} DMA_Stream_TypeDef;
typedef struct {
  uint32_t Direction, MemDataAlignment, PeriphDataAlignment, MemInc, PeriphInc,
      Mode;
} DMA_InitTypeDef;
typedef struct {
  DMA_Stream_TypeDef *Instance;
  DMA_InitTypeDef Init;
} DMA_HandleTypeDef;
#define DMA_MDATAALIGN_HALFWORD 1
#define DMA_MDATAALIGN_BYTE 0
#define DMA_PDATAALIGN_HALFWORD 1
#define DMA_PDATAALIGN_BYTE 0
#define DMA_MINC_ENABLE 1
#define DMA_PINC_DISABLE 0
#define DMA_NORMAL 0
#define DMA_MEMORY_TO_PERIPH 1
#define DMA_PERIPH_TO_MEMORY 0
#define DMA_SxCR_EN 1
#define HAL_SPI_STATE_READY 0
#define GPIO_MODE_IT_RISING 20
#define GPIO_MODE_IT_FALLING 21
#define GPIO_MODE_IT_RISING_FALLING 22
uint32_t __get_PRIMASK(void);
void __disable_irq(void);
void __set_PRIMASK(uint32_t);
typedef struct {
  SPI_InitTypeDef Init;
  int state;
  uint32_t error;
  DMA_HandleTypeDef *hdmatx, *hdmarx;
} SPI_HandleTypeDef;
typedef struct {
  uint32_t ClockSpeed, DutyCycle, AddressingMode, DualAddressMode,
      GeneralCallMode, NoStretchMode;
} I2C_InitTypeDef;
typedef struct {
  I2C_InitTypeDef Init;
  int state;
  uint32_t error;
  DMA_HandleTypeDef *hdmatx, *hdmarx;
} I2C_HandleTypeDef;
#define SPI_BAUDRATEPRESCALER_2 0
#define SPI_BAUDRATEPRESCALER_4 8
#define SPI_BAUDRATEPRESCALER_8 16
#define SPI_BAUDRATEPRESCALER_16 24
#define SPI_BAUDRATEPRESCALER_32 32
#define SPI_BAUDRATEPRESCALER_64 40
#define SPI_BAUDRATEPRESCALER_128 48
#define SPI_BAUDRATEPRESCALER_256 56
#define SPI_MODE_MASTER 1
#define SPI_DIRECTION_2LINES 0
#define SPI_DATASIZE_8BIT 0
#define SPI_DATASIZE_16BIT 1
#define SPI_POLARITY_HIGH 1
#define SPI_POLARITY_LOW 0
#define SPI_PHASE_2EDGE 1
#define SPI_PHASE_1EDGE 0
#define SPI_NSS_SOFT 1
#define SPI_FIRSTBIT_LSB 1
#define SPI_FIRSTBIT_MSB 0
#define SPI_TIMODE_DISABLE 0
#define SPI_CRCCALCULATION_DISABLE 0
#define I2C_DUTYCYCLE_2 0
#define I2C_ADDRESSINGMODE_7BIT 0
#define I2C_DUALADDRESS_DISABLE 0
#define I2C_GENERALCALL_DISABLE 0
#define I2C_NOSTRETCH_DISABLE 0
#define HAL_I2C_STATE_READY 0
#define HAL_I2C_ERROR_NONE 0
#define HAL_I2C_ERROR_AF 4
#define I2C_FIRST_FRAME 1
#define I2C_LAST_FRAME 2
int HAL_SPI_Init(SPI_HandleTypeDef *);
int HAL_SPI_DeInit(SPI_HandleTypeDef *);
int HAL_SPI_Transmit(SPI_HandleTypeDef *, uint8_t *, uint16_t, uint32_t);
int HAL_SPI_TransmitReceive(SPI_HandleTypeDef *, uint8_t *, uint8_t *, uint16_t,
                            uint32_t);
int HAL_I2C_Init(I2C_HandleTypeDef *);
int HAL_I2C_DeInit(I2C_HandleTypeDef *);
int HAL_I2C_GetState(I2C_HandleTypeDef *);
uint32_t HAL_I2C_GetError(I2C_HandleTypeDef *);
int HAL_I2C_Master_Seq_Transmit_IT(I2C_HandleTypeDef *, uint16_t, uint8_t *,
                                   uint16_t, uint32_t);
int HAL_I2C_Master_Seq_Receive_IT(I2C_HandleTypeDef *, uint16_t, uint8_t *,
                                  uint16_t, uint32_t);
int HAL_I2C_Master_Transmit(I2C_HandleTypeDef *, uint16_t, uint8_t *, uint16_t,
                            uint32_t);
int HAL_I2C_Master_Receive(I2C_HandleTypeDef *, uint16_t, uint8_t *, uint16_t,
                           uint32_t);
uint32_t HAL_GetTick(void);
int HAL_SPI_Transmit_DMA(SPI_HandleTypeDef *, uint8_t *, uint16_t);
int HAL_SPI_TransmitReceive_DMA(SPI_HandleTypeDef *, uint8_t *, uint8_t *,
                                uint16_t);
int HAL_SPI_Abort(SPI_HandleTypeDef *);
int HAL_SPI_GetState(SPI_HandleTypeDef *);
uint32_t HAL_SPI_GetError(SPI_HandleTypeDef *);
int HAL_DMA_Abort(DMA_HandleTypeDef *);
int HAL_I2C_Master_Transmit_DMA(I2C_HandleTypeDef *, uint16_t, uint8_t *,
                                uint16_t);
int HAL_I2C_Master_Receive_DMA(I2C_HandleTypeDef *, uint16_t, uint8_t *,
                               uint16_t);
int HAL_I2C_Master_Seq_Transmit_DMA(I2C_HandleTypeDef *, uint16_t, uint8_t *,
                                    uint16_t, uint32_t);
int HAL_I2C_Master_Seq_Receive_DMA(I2C_HandleTypeDef *, uint16_t, uint8_t *,
                                   uint16_t, uint32_t);
void model_step(void);
void model_advance_ms(unsigned);
void model_gpio_raise(int, int);
void model_gpio_pulse(int, int);
void model_dma_setup(SPI_HandleTypeDef *, I2C_HandleTypeDef *);
extern int model_hold_abort;
extern int model_partial_start;
#endif
