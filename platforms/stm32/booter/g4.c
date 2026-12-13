/* NilFramework bootloader for STM32G4: registers only, no HAL, no interrupts.
 *
 * Runs on the reset clock (HSI16) and talks 115200 8N1 on the board console
 * UART, the same port and settings as the debug agent of an application. */
#include "booter.h"
#include "stm32g4xx.h"

#ifndef BOOTER_UART
#define BOOTER_UART USART2 /* PA2 TX, PA3 RX, alternate function 7. */
#endif

extern uint32_t _sidata, _sdata, _edata, _sbss, _ebss, _estack, _request;
int main(void);

static const BooterLayout layout = {BOOTER_BOARD_ID, BOOTER_REVISION, BOOTER_CHIP, BOOTER_APP_BASE,
                                    BOOTER_FLASH_END, BOOTER_RECORD_ADDRESS, BOOTER_PAGE_BYTES};

__attribute__((naked, noreturn)) void Reset_Handler(void)
{
    __asm__ volatile("ldr r0, =_estack\n mov sp, r0\n bl booter_start\n b .");
}

static void fault(void) { for (;;) {} }

__attribute__((section(".isr_vector"), used)) static void (*const vectors[16])(void) = {
    (void (*)(void))(uintptr_t)&_estack, Reset_Handler, fault, fault, fault, fault, fault, 0, 0, 0, 0, fault, fault, 0, fault, fault};

void booter_start(void)
{
    uint32_t *source = &_sidata;
    for (uint32_t *target = &_sdata; target < &_edata;) *target++ = *source++;
    for (uint32_t *target = &_sbss; target < &_ebss;) *target++ = 0;
    main();
    for (;;) {}
}

int bp_getc(void)
{
    if (BOOTER_UART->ISR & (USART_ISR_ORE | USART_ISR_FE | USART_ISR_NE)) BOOTER_UART->ICR = USART_ICR_ORECF | USART_ICR_FECF | USART_ICR_NECF;
    return BOOTER_UART->ISR & USART_ISR_RXNE ? (int)(BOOTER_UART->RDR & 0xff) : -1;
}

void bp_putc(uint8_t value)
{
    while (!(BOOTER_UART->ISR & USART_ISR_TXE)) {}
    BOOTER_UART->TDR = value;
}

const uint8_t *bp_flash(uint32_t address) { return (const uint8_t *)address; }

#define FLASH_ERRORS (FLASH_SR_OPERR | FLASH_SR_PROGERR | FLASH_SR_WRPERR | FLASH_SR_PGAERR | FLASH_SR_SIZERR | FLASH_SR_PGSERR | FLASH_SR_MISERR | FLASH_SR_FASTERR)

static int flash_wait(void)
{
    while (FLASH->SR & FLASH_SR_BSY) {}
    uint32_t status = FLASH->SR;
    FLASH->SR = status & (FLASH_ERRORS | FLASH_SR_EOP);
    return status & FLASH_ERRORS ? -1 : 0;
}

static int flash_unlock(void)
{
    flash_wait();
    if (FLASH->CR & FLASH_CR_LOCK) {
        FLASH->KEYR = 0x45670123u;
        FLASH->KEYR = 0xcdef89abu;
    }
    return FLASH->CR & FLASH_CR_LOCK ? -1 : 0;
}

int bp_erase(uint32_t address)
{
    /* The bootloader's own pages are never erased, whatever the caller asks. */
    if (address != BOOTER_RECORD_ADDRESS && (address < BOOTER_APP_BASE || address >= BOOTER_FLASH_END)) return -1;
    if (flash_unlock()) return -1;
    uint32_t page = (address - FLASH_BASE) / BOOTER_PAGE_BYTES;
    FLASH->CR = FLASH_CR_PER | page << FLASH_CR_PNB_Pos;
    FLASH->CR |= FLASH_CR_STRT;
    int result = flash_wait();
    FLASH->CR = FLASH_CR_LOCK;
    return result;
}

int bp_write(uint32_t address, const uint8_t *data, uint32_t length)
{
    if ((address | length) & 7) return -1;
    if (address != BOOTER_RECORD_ADDRESS && (address < BOOTER_APP_BASE || address + length > BOOTER_FLASH_END)) return -1;
    if (flash_unlock()) return -1;
    int result = 0;
    FLASH->CR = FLASH_CR_PG;
    for (uint32_t offset = 0; offset < length && !result; offset += 8) {
        uint32_t low = 0, high = 0;
        for (int index = 3; index >= 0; index--) {
            low = low << 8 | data[offset + (uint32_t)index];
            high = high << 8 | data[offset + 4 + (uint32_t)index];
        }
        /* One ECC word: two 32-bit writes, then the chip programs it. */
        *(volatile uint32_t *)(address + offset) = low;
        *(volatile uint32_t *)(address + offset + 4) = high;
        result = flash_wait();
    }
    FLASH->CR = FLASH_CR_LOCK;
    return result;
}

static void uart_start(void)
{
    RCC->AHB2ENR |= RCC_AHB2ENR_GPIOAEN;
    RCC->APB1ENR1 |= RCC_APB1ENR1_USART2EN;
    (void)RCC->APB1ENR1;
    GPIOA->AFR[0] = (GPIOA->AFR[0] & ~0x0000ff00u) | 0x00007700u;
    GPIOA->PUPDR = (GPIOA->PUPDR & ~0x000000f0u) | 0x00000040u; /* Pull-up on RX: an open line is idle, not noise. */
    GPIOA->MODER = (GPIOA->MODER & ~0x000000f0u) | 0x000000a0u;
    BOOTER_UART->BRR = 16000000u / 115200u;
    BOOTER_UART->CR1 = USART_CR1_TE | USART_CR1_RE | USART_CR1_UE;
}

static void uart_stop(void)
{
    while (!(BOOTER_UART->ISR & USART_ISR_TC)) {}
    BOOTER_UART->CR1 = 0;
    RCC->APB1RSTR1 |= RCC_APB1RSTR1_USART2RST;
    RCC->APB1RSTR1 &= ~RCC_APB1RSTR1_USART2RST;
    RCC->APB1ENR1 &= ~RCC_APB1ENR1_USART2EN;
    GPIOA->MODER |= 0x000000f0u;
    GPIOA->PUPDR &= ~0x000000f0u;
    GPIOA->AFR[0] &= ~0x0000ff00u;
    RCC->AHB2ENR &= ~RCC_AHB2ENR_GPIOAEN;
}

static int button_held(void)
{
#ifdef BOOTER_BUTTON_PORT
    /* A person can always reach the bootloader: hold the button through reset. */
    RCC->AHB2ENR |= BOOTER_BUTTON_CLOCK;
    (void)RCC->AHB2ENR;
    BOOTER_BUTTON_PORT->MODER &= ~(3u << (2 * BOOTER_BUTTON_PIN));
    for (volatile int wait = 0; wait < 2000; wait++) {}
    int held = ((BOOTER_BUTTON_PORT->IDR >> BOOTER_BUTTON_PIN) & 1u) == BOOTER_BUTTON_ACTIVE;
    BOOTER_BUTTON_PORT->MODER |= 3u << (2 * BOOTER_BUTTON_PIN);
    RCC->AHB2ENR &= ~BOOTER_BUTTON_CLOCK;
    return held;
#else
    return 0;
#endif
}

static int vectors_plausible(void)
{
    const uint32_t *app = (const uint32_t *)BOOTER_APP_BASE;
    return app[0] > BOOTER_RAM_BASE && app[0] <= BOOTER_RAM_BASE + BOOTER_RAM_BYTES && !(app[0] & 3) &&
           (app[1] & 1) && app[1] > BOOTER_APP_BASE && app[1] < BOOTER_FLASH_END;
}

__attribute__((noreturn)) static void start_application(void)
{
    const uint32_t *app = (const uint32_t *)BOOTER_APP_BASE;
    SCB->VTOR = BOOTER_APP_BASE;
    __asm__ volatile("msr msp, %0\n bx %1" :: "r"(app[0]), "r"(app[1]));
    for (;;) {}
}

int main(void)
{
    volatile uint32_t *request = &_request;
    int requested = *request == BOOTER_REQUEST;
    *request = 0;
    if (!requested && !button_held() && vectors_plausible() && booter_app_valid(&layout)) start_application();
    uart_start();
    while (!booter_poll(&layout)) {}
    uart_stop();
    /* A reset, not a jump: the application starts from the same state as after power-on. */
    NVIC_SystemReset();
    for (;;) {}
}
