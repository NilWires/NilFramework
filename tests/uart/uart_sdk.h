#ifndef UART_SDK_H
#define UART_SDK_H
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#if defined(NILFRAMEWORK_RP2354)
#include "../pico_devices/sdk/pico/time.h"
#include "hardware/gpio.h"
#include "pico/platform.h"
#define GPIO_FUNC_UART 2
#define GPIO_OVERRIDE_NORMAL 0
#define GPIO_OVERRIDE_INVERT 1
#define UART0_IRQ 20
#define UART1_IRQ 21
#define PICO_SHARED_IRQ_HANDLER_DEFAULT_ORDER_PRIORITY 128
#define UART_UARTDR_OE_BITS 0x800
#define UART_UARTDR_PE_BITS 0x200
#define UART_UARTDR_FE_BITS 0x100
#define UART_UARTDR_BE_BITS 0x400
#define UART_UARTFR_BUSY_BITS 8
#define UART_PARITY_NONE 0
#define UART_PARITY_ODD 1
#define UART_PARITY_EVEN 2
#define UART_FUNCSEL_NUM(u, p) (2 + 0 * (p) + 0 * (u)->unit)
typedef struct {
  volatile uint32_t dr, fr;
} uart_hw_t;
typedef struct {
  int unit, enabled;
  uart_hw_t hw;
} uart_inst_t;
extern uart_inst_t model_uart[2];
#define uart0 (&model_uart[0])
#define uart1 (&model_uart[1])
static inline uart_hw_t *uart_get_hw(uart_inst_t *u) { return &u->hw; }
unsigned uart_init(uart_inst_t *, unsigned);
void uart_deinit(uart_inst_t *);
bool uart_is_enabled(uart_inst_t *), uart_is_readable(uart_inst_t *),
    uart_is_writable(uart_inst_t *);
void uart_putc_raw(uart_inst_t *, char);
unsigned uart_set_baudrate(uart_inst_t *, unsigned);
void uart_set_format(uart_inst_t *, unsigned, unsigned, int),
    uart_set_hw_flow(uart_inst_t *, bool, bool),
    uart_set_translate_crlf(uart_inst_t *, bool),
    uart_set_irq_enables(uart_inst_t *, bool, bool);
void gpio_set_inover(unsigned, int), gpio_set_outover(unsigned, int);
void irq_add_shared_handler(unsigned, void (*)(void), unsigned),
    irq_remove_handler(unsigned, void (*)(void)),
    irq_set_enabled(unsigned, bool);
void sleep_ms(unsigned);
#else
#include "sdk_model.h"
#define GPIO_MODE_AF_PP 2
#define GPIO_SPEED_FREQ_HIGH 3
#define UART_NUM_MAX 3
#define SOC_UART_HP_NUM 2
#define UART_PARITY_DISABLE 0
#define UART_PARITY_ODD 1
#define UART_PARITY_EVEN 2
#define UART_STOP_BITS_1 1
#define UART_STOP_BITS_2 2
#define UART_STOP_BITS_1_5 3
#define UART_HW_FLOWCTRL_CTS_RTS 3
#define UART_HW_FLOWCTRL_DISABLE 0
#define UART_SCLK_DEFAULT 0
#define UART_SIGNAL_TXD_INV 1
#define UART_SIGNAL_RXD_INV 2
#define UART_FIFO_OVF 1
#define UART_BUFFER_FULL 2
#define UART_PARITY_ERR 3
#define UART_FRAME_ERR 4
#define UART_BREAK 5
typedef int uart_word_length_t;
typedef void *QueueHandle_t;
typedef struct {
  int type;
} uart_event_t;
typedef struct {
  int baud_rate, data_bits, parity, stop_bits, flow_ctrl, rx_flow_ctrl_thresh,
      source_clk;
} uart_config_t;
int uart_param_config(int, const uart_config_t *),
    uart_set_line_inverse(int, unsigned), uart_set_pin(int, int, int, int, int),
    uart_driver_install(int, int, int, int, QueueHandle_t *, int),
    uart_driver_delete(int);
bool uart_is_driver_installed(int);
int uart_flush_input(int);
int uart_read_bytes(int, void *, uint32_t, uint32_t),
    uart_tx_chars(int, const char *, uint32_t),
    uart_wait_tx_done(int, uint32_t),
    xQueueReceive(QueueHandle_t, void *, unsigned);
void vTaskDelay(unsigned);
#define UART_WORDLENGTH_9B 9
#define UART_WORDLENGTH_8B 8
#define UART_STOPBITS_1 1
#define UART_STOPBITS_2 2
#define UART_PARITY_NONE 0
#define UART_MODE_TX_RX 3
#define UART_HWCONTROL_RTS_CTS 3
#define UART_HWCONTROL_NONE 0
#define UART_OVERSAMPLING_16 16
#define UART_FLAG_TXE 1
#define UART_FLAG_TC 2
#define HAL_UART_STATE_READY 0
#define HAL_UART_STATE_BUSY_RX 1
#define HAL_UART_ERROR_ORE 1
#define HAL_UART_ERROR_PE 2
#define HAL_UART_ERROR_FE 4
#define HAL_UART_ERROR_NE 8
#define IS_UART_INSTANCE(p) ((p) != 0)
typedef struct {
  volatile uint32_t DR;
} USART_TypeDef;
typedef struct {
  uint32_t BaudRate, WordLength, StopBits, Parity, Mode, HwFlowCtl,
      OverSampling;
} UART_InitTypeDef;
typedef struct {
  USART_TypeDef *Instance;
  UART_InitTypeDef Init;
  int RxState;
  uint32_t error;
  uint8_t *rx;
  int installed;
} UART_HandleTypeDef;
HAL_StatusTypeDef HAL_UART_Init(UART_HandleTypeDef *),
    HAL_UART_DeInit(UART_HandleTypeDef *), HAL_UART_Abort(UART_HandleTypeDef *),
    HAL_UART_AbortReceive(UART_HandleTypeDef *),
    HAL_UART_Receive_IT(UART_HandleTypeDef *, uint8_t *, uint16_t);
uint32_t HAL_UART_GetError(UART_HandleTypeDef *);
int uart_flag(UART_HandleTypeDef *, int);
#define __HAL_UART_GET_FLAG(h, f) uart_flag(h, f)
void HAL_Delay(unsigned);
extern UART_HandleTypeDef model_handle;
#endif
void model_inject(int, int), model_hold(int), model_fault(int);
int model_units(void), model_tx_count(void), model_tx_byte(int),
    model_uart_fault(int);
void model_tick(unsigned);
#endif
