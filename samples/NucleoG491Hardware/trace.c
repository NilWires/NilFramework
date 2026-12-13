/* Test-only VCOM diagnostics. Peripheral tests themselves run in C#. */
#include "nilframework_stm32_hal.h"
#include "nilframework_runtime.h"
#include <stdio.h>

extern HaContext hex_app_context;
static UART_HandleTypeDef console;
static int initialized;
static size_t soak_payload, soak_objects, soak_largest;

/* Diagnostic conversion timing excludes managed allocations and stress GC.
 * The caller owns an idle I2cDevice; all functional reads still use C# APIs. */
int g491_ads_conversion_ms(void)
{
    I2C_HandleTypeDef *h=hex_board_devices_config.i2c[0].instance;
    uint8_t config[3]={1,0xc3,3},pointer=1,value[2];
    uint32_t began=HAL_GetTick();
    if(HAL_I2C_Master_Transmit(h,0x48<<1,config,3,100)!=HAL_OK)return -1;
    do {
        if(HAL_I2C_Master_Transmit(h,0x48<<1,&pointer,1,100)!=HAL_OK ||
           HAL_I2C_Master_Receive(h,0x48<<1,value,2,100)!=HAL_OK)return -2;
        if(value[0]&0x80)return (int)(HAL_GetTick()-began);
    }while(HAL_GetTick()-began<500);
    return -3;
}

int g491_ads_raw_reference(void)
{
    I2C_HandleTypeDef *h=hex_board_devices_config.i2c[0].instance;
    uint8_t pointer=0,value[2];
    if(HAL_I2C_Master_Transmit(h,0x48<<1,&pointer,1,100)!=HAL_OK ||
       HAL_I2C_Master_Receive(h,0x48<<1,value,2,100)!=HAL_OK)return 65536;
    int raw=((int)value[0]<<8)|value[1];
    return raw>=32768?raw-65536:raw;
}

int g491_i2c_activity(void)
{
    I2C_HandleTypeDef *h = hex_board_devices_config.i2c[0].instance;
    int flags=0;
    if (h->hdmatx && h->hdmatx->Instance) {
        if (h->hdmatx->Instance->CCR & DMA_CCR_EN) flags|=1;
        if (h->hdmatx->Instance->CNDTR) flags|=4;
    }
    if (h->hdmarx && h->hdmarx->Instance) {
        if (h->hdmarx->Instance->CCR & DMA_CCR_EN) flags|=2;
        if (h->hdmarx->Instance->CNDTR) flags|=8;
    }
    if (I2C1->ISR & I2C_ISR_BUSY) flags|=16;
    return flags;
}

int g491_soak_snapshot(int round,int elapsed,int continuations,int emit)
{
    HaHeapStats stats;
    if (ha_heap_stats(&hex_app_context,&stats)!=HA_OK) return -1;
    int handles=0;
    for (HaHandle *p=hex_app_context.handles;p;p=p->next) handles++;
    if (!round) {soak_payload=stats.allocated_payload_bytes;soak_objects=stats.objects;soak_largest=stats.largest_free_payload_bytes;}
    int failed=handles || continuations || stats.allocated_payload_bytes>soak_payload+256 ||
        stats.objects>soak_objects+2 || stats.largest_free_payload_bytes+512<soak_largest;
    if (emit || failed) {
        char line[300];
        int n=snprintf(line,sizeof(line),"G491 soak round=%d elapsed_ms=%d heap=%lu objects=%lu free=%lu largest=%lu handles=%d continuations=%d allocations=%lu gc=%lu failed=%d\r\n",
            round,elapsed,(unsigned long)stats.allocated_payload_bytes,(unsigned long)stats.objects,
            (unsigned long)stats.free_payload_bytes,(unsigned long)stats.largest_free_payload_bytes,
            handles,continuations,(unsigned long)stats.allocations,(unsigned long)stats.collections,failed);
        if (!initialized || n<0 || n>=(int)sizeof(line) || HAL_UART_Transmit(&console,(uint8_t*)line,(uint16_t)n,100)!=HAL_OK) return -2;
    }
    return failed ? -3 : 0;
}

void g491_message(const uint8_t *text, int length)
{
    if (!initialized || length < 0 || length > 512 || (!text && length)) return;
    static const uint8_t prefix[] = "Managed exception: ";
    HAL_UART_Transmit(&console, (uint8_t *)prefix, sizeof(prefix)-1, 100);
    HAL_UART_Transmit(&console, (uint8_t *)text, (uint16_t)length, 100);
    HAL_UART_Transmit(&console, (uint8_t *)"\r\n", 2, 100);
}

/* Test-only stand-in for a service channel: wait for one command byte on the
 * console RX line, then restart into the system-memory bootloader. */
void hex_stm32_enter_system_loader(void);
int g491_wait_loader_command(int milliseconds)
{
    if (!initialized) return -1;
    __HAL_UART_DISABLE(&console);
    SET_BIT(console.Instance->CR1, USART_CR1_RE);
    __HAL_UART_ENABLE(&console);
    uint32_t began = HAL_GetTick();
    while (HAL_GetTick() - began < (uint32_t)milliseconds) {
        if (console.Instance->ISR & USART_ISR_ORE) console.Instance->ICR = USART_ICR_ORECF;
        if ((console.Instance->ISR & USART_ISR_RXNE) && (uint8_t)console.Instance->RDR == 'B') {
            HAL_Delay(20);
            hex_stm32_enter_system_loader();
        }
    }
    return 0;
}

/* Electrical level of USART1 RX (PA10): wiring evidence for the peer test. */
int g491_rx_level(void)
{
    return HAL_GPIO_ReadPin(GPIOA, GPIO_PIN_10) == GPIO_PIN_SET;
}

/* Electrical SDA level of I2C1 (PB9); valid in alternate-function mode. */
int g491_sda_level(void)
{
    return HAL_GPIO_ReadPin(GPIOB, GPIO_PIN_9) == GPIO_PIN_SET;
}

int g491_handles(void)
{
    int count = 0;
    for (HaHandle *handle = hex_app_context.handles; handle; handle = handle->next) count++;
    return count;
}

void g491_raise_exti(void)
{
    /* SWIER is latched, unlike a physical transition. A trigger while masked
     * can leave it set; re-arm the test generator before the next pulse. */
    __HAL_GPIO_EXTI_CLEAR_IT(GPIO_PIN_13);
    EXTI->SWIER1 |= GPIO_PIN_13;
    __DSB();
    __ISB();
}

int g491_trace(int stage, int first, int second)
{
    if (!initialized) {
        __HAL_RCC_GPIOA_CLK_ENABLE();
        __HAL_RCC_USART2_CLK_ENABLE();
        GPIO_InitTypeDef pins = {.Pin=GPIO_PIN_2|GPIO_PIN_3,
            .Mode=GPIO_MODE_AF_PP,.Pull=GPIO_PULLUP,.Speed=GPIO_SPEED_FREQ_HIGH,
            .Alternate=GPIO_AF7_USART2};
        HAL_GPIO_Init(GPIOA, &pins);
        console.Instance = USART2;
        console.Init = (UART_InitTypeDef){.BaudRate=115200,
            .WordLength=UART_WORDLENGTH_8B,.StopBits=UART_STOPBITS_1,
            .Parity=UART_PARITY_NONE,.Mode=UART_MODE_TX,
            .HwFlowCtl=UART_HWCONTROL_NONE,.OverSampling=UART_OVERSAMPLING_16};
        if (HAL_UART_Init(&console) != HAL_OK) return -1;
        initialized = 1;
    }
    HaHeapStats stats;
    if (ha_heap_stats(&hex_app_context, &stats) != HA_OK) return -2;
    char text[160];
    int length = snprintf(text, sizeof(text),
        "G491 stage=%d a=%d b=%d heap=%lu objects=%lu gc=%lu\r\n",
        stage, first, second, (unsigned long)stats.allocated_payload_bytes,
        (unsigned long)stats.objects, (unsigned long)stats.collections);
    if (length < 0 || length >= (int)sizeof(text)) return -3;
    if (HAL_UART_Transmit(&console, (uint8_t *)text, (uint16_t)length, 100) != HAL_OK) return -4;
    if (stage == 24 || stage == 90) {
        length = snprintf(text, sizeof(text), "EXTI13 imr=%lu pending=%lu software=%lu\r\n",
            (unsigned long)((EXTI->IMR1 >> 13) & 1u),
            (unsigned long)((EXTI->PR1 >> 13) & 1u),
            (unsigned long)((EXTI->SWIER1 >> 13) & 1u));
        if (length > 0 && length < (int)sizeof(text))
            HAL_UART_Transmit(&console, (uint8_t *)text, (uint16_t)length, 100);
    }
    return 0;
}
