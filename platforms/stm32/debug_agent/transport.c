/* Debug-agent transport over one UART (115200 8N1). Debug firmware only.
 * The agent runs at compiler-inserted safe points on the managed owner; this
 * file only buffers received bytes in the UART interrupt and writes replies.
 * The UART is the board's console (USART2 on the supported Nucleo boards, which
 * route it to the ST-LINK virtual COM port); any USB-UART adapter on the same
 * pins works identically. */
#include "nilframework_stm32_hal.h"
#include "usb_debug.h"
#if !defined(HEX_AGENT_FLASH_BYTES) || !defined(HEX_AGENT_RAM_BASE) || !defined(HEX_AGENT_RAM_BYTES)
#error The build must provide the Flash size and RAM window the agent may read
#endif
#if defined(NILFRAMEWORK_STM32_G4)
#define AGENT_UART USART2
#define AGENT_IRQ USART2_IRQn
#define AGENT_HANDLER USART2_IRQHandler
#define AGENT_CLOCKS() do { __HAL_RCC_GPIOA_CLK_ENABLE(); __HAL_RCC_USART2_CLK_ENABLE(); } while (0)
#define AGENT_PORT GPIOA
#define AGENT_PINS (GPIO_PIN_2 | GPIO_PIN_3)
#define AGENT_AF GPIO_AF7_USART2
#else
#error The UART debug agent is implemented for STM32G4 only
#endif
const uint32_t hex_stm32_agent_no_fp[34];
static UART_HandleTypeDef uart;
static volatile uint8_t ring[256];
static volatile uint32_t head, tail, overruns;
void hex_stm32_enter_system_loader(void);

void AGENT_HANDLER(void)
{
    uint32_t status = AGENT_UART->ISR;
    if (status & (USART_ISR_ORE | USART_ISR_FE | USART_ISR_NE | USART_ISR_PE)) {
        AGENT_UART->ICR = USART_ICR_ORECF | USART_ICR_FECF | USART_ICR_NECF | USART_ICR_PECF;
        overruns++;
    }
    if (status & USART_ISR_RXNE) {
        uint8_t value = (uint8_t)AGENT_UART->RDR;
        uint32_t next = (head + 1u) % sizeof(ring);
        /* A full ring drops the byte; the remote stub resends after a checksum failure. */
        if (next != tail) { ring[head] = value; head = next; } else overruns++;
    }
}
void ha_usb_debug_init(void)
{
    AGENT_CLOCKS();
    GPIO_InitTypeDef pins = {.Pin = AGENT_PINS, .Mode = GPIO_MODE_AF_PP, .Pull = GPIO_PULLUP,
                             .Speed = GPIO_SPEED_FREQ_HIGH, .Alternate = AGENT_AF};
    HAL_GPIO_Init(AGENT_PORT, &pins);
    uart.Instance = AGENT_UART;
    uart.Init = (UART_InitTypeDef){.BaudRate = 115200, .WordLength = UART_WORDLENGTH_8B,
        .StopBits = UART_STOPBITS_1, .Parity = UART_PARITY_NONE, .Mode = UART_MODE_TX_RX,
        .HwFlowCtl = UART_HWCONTROL_NONE, .OverSampling = UART_OVERSAMPLING_16};
    if (HAL_UART_Init(&uart) != HAL_OK) return;
    head = tail = 0;
    SET_BIT(AGENT_UART->CR1, USART_CR1_RXNEIE);
    HAL_NVIC_SetPriority(AGENT_IRQ, 14, 0);
    HAL_NVIC_EnableIRQ(AGENT_IRQ);
}
int ha_usb_read(void)
{
    if (head == tail) return -1;
    uint8_t value = ring[tail];
    tail = (tail + 1u) % sizeof(ring);
    return value;
}
void ha_usb_write(const char *data, size_t count)
{
    for (size_t i = 0; i < count; i++) {
        while (!(AGENT_UART->ISR & USART_ISR_TXE)) {}
        AGENT_UART->TDR = (uint8_t)data[i];
    }
}
/* A UART has no connection state: the agent is reachable whenever it runs. */
int ha_usb_connected(void) { return uart.Instance != NULL; }
int ha_usb_can_stop(void) { return uart.Instance != NULL && !__get_PRIMASK() && !__get_BASEPRI() && !__get_IPSR(); }
void ha_usb_idle(void) {}
int ha_usb_readable(uint32_t address, uint32_t count)
{
    uint32_t end = address + count;
    if (end < address) return 0;
    return (address >= 0x08000000u && end <= 0x08000000u + HEX_AGENT_FLASH_BYTES) ||
           (address >= HEX_AGENT_RAM_BASE && end <= HEX_AGENT_RAM_BASE + HEX_AGENT_RAM_BYTES);
}
void ha_usb_enter_loader(void)
{
    while (!(AGENT_UART->ISR & USART_ISR_TC)) {}
    hex_stm32_enter_system_loader();
}
/* Console text: wrapped by the agent while a debugger is attached. */
void hex_stm32_agent_console(const char *text, int count)
{
    if (count <= 0 || !uart.Instance) return;
    if (ha_usb_debug_attached()) { if (ha_usb_can_stop()) ha_usb_debug_console(text, (size_t)count); }
    else ha_usb_write(text, (size_t)count);
}
