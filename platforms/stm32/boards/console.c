/* The console of an STM32 board: the boot result line, and the text of the managed Console and
   Debug classes. User peripheral UART routes remain separate. */
#include "nilframework_stm32_hal.h"
#include <stdint.h>
#include <stdio.h>
#ifdef HA_USB_DEBUG
/* The debug agent owns the console UART or the USB port; text goes through it. */
void hex_stm32_agent_console(const char *,int);
void hex_device_log_result(int result,int status){
    char text[96];int n=snprintf(text,sizeof(text),"NilFramework C#/GC result=%d status=%d\r\n",result,status);
    if(n>0 && n<(int)sizeof(text))hex_stm32_agent_console(text,n);
}
/* Returns the number of bytes taken, or a negative value when there is no console. */
int32_t hex_console_write(const uint8_t *text,int32_t count){
    if(!text || count<0)return -22;
    hex_stm32_agent_console((const char *)text,count);
    return count;
}
#else
/* The UART that the on-board ST-LINK of a Nucleo board shows to the host as a serial port. */
static UART_HandleTypeDef console_uart;
static int console_open(void){
    if(console_uart.Instance)return 1;
#if defined(NILFRAMEWORK_STM32_G0) || defined(NILFRAMEWORK_STM32_G4)
    __HAL_RCC_GPIOA_CLK_ENABLE();__HAL_RCC_USART2_CLK_ENABLE();
    GPIO_TypeDef *gpio=GPIOA;uint32_t pins=GPIO_PIN_2|GPIO_PIN_3;USART_TypeDef *unit=USART2;
    uint32_t af=
#if defined(NILFRAMEWORK_STM32_G0)
        GPIO_AF1_USART2;
#else
        GPIO_AF7_USART2;
#endif
#elif defined(NILFRAMEWORK_STM32_H7) || defined(STM32F412Zx)
    __HAL_RCC_GPIOD_CLK_ENABLE();__HAL_RCC_USART3_CLK_ENABLE();
    GPIO_TypeDef *gpio=GPIOD;uint32_t pins=GPIO_PIN_8|GPIO_PIN_9;USART_TypeDef *unit=USART3;uint32_t af=GPIO_AF7_USART3;
#else
    return 0;
#endif
#if defined(NILFRAMEWORK_STM32_G0) || defined(NILFRAMEWORK_STM32_G4) || defined(NILFRAMEWORK_STM32_H7) || defined(STM32F412Zx)
    GPIO_InitTypeDef g={.Pin=pins,.Mode=GPIO_MODE_AF_PP,.Pull=GPIO_PULLUP,.Speed=GPIO_SPEED_FREQ_HIGH,.Alternate=af};HAL_GPIO_Init(gpio,&g);
    UART_HandleTypeDef uart={.Instance=unit,.Init={.BaudRate=115200,.WordLength=UART_WORDLENGTH_8B,.StopBits=UART_STOPBITS_1,.Parity=UART_PARITY_NONE,.Mode=UART_MODE_TX,.HwFlowCtl=UART_HWCONTROL_NONE,.OverSampling=UART_OVERSAMPLING_16}};
    if(HAL_UART_Init(&uart)!=HAL_OK)return 0;
    console_uart=uart;return 1;
#endif
}
void hex_device_log_result(int result,int status){
    if(!console_open())return;
    char text[96];int n=snprintf(text,sizeof(text),"NilFramework C#/GC result=%d status=%d\r\n",result,status);
    if(n>0 && n<(int)sizeof(text))HAL_UART_Transmit(&console_uart,(uint8_t*)text,(uint16_t)n,100);
}
/* Returns the number of bytes written, or a negative value when the board has no console: the
   managed side then keeps the text. Only a board whose build says that these pins belong to
   the ST-LINK port (HX_BOARD_CONSOLE_VCOM) writes here while the application runs; on any other
   board the pins may be the application's. The write waits for the UART: 87 us a byte. */
int32_t hex_console_write(const uint8_t *text,int32_t count){
    if(!text || count<0)return -22;
#ifdef HX_BOARD_CONSOLE_VCOM
    if(!console_open())return -6;
    int32_t done=0;
    while(done<count){
        int32_t part=count-done>256?256:count-done;
        if(HAL_UART_Transmit(&console_uart,(uint8_t*)text+done,(uint16_t)part,100)!=HAL_OK)return done?done:-5;
        done+=part;
    }
    return done;
#else
    return -6;
#endif
}
#endif
