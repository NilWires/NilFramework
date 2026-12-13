#ifndef NILFRAMEWORK_UART_H
#define NILFRAMEWORK_UART_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
/* Additive platform API, runtime ABI 5 and existing board structs unchanged.
   COM1..COMn follow route order. Descriptors copied, HAL handles board-owned.
   Owner task only except hex_uart_rx/STM32 callback forwarding (ISR POD only).
 */
typedef struct {
  int unit, tx, rx, rts, cts;
  void *instance;
  uint32_t alternate, clock_hz;
} HexUartRoute;
typedef struct {
  uint32_t version;
  const HexUartRoute *routes;
  int count;
} HexUartConfig;
int hex_uart_init(const HexUartConfig *);
int hex_uart_deinit(void);
int hex_uart_recover(void);
int32_t hex_uart_count(void);
#if defined(NILFRAMEWORK_ESP32)
int32_t hex_esp32_uart_function(int32_t function,int32_t pin,int32_t write);
#endif
int32_t hex_uart_validate(int32_t index, int32_t baud, int32_t parity,
                          int32_t bits, int32_t stop, int32_t handshake,
                          int32_t invert, int32_t size);
int32_t hex_uart_open(int32_t index, int32_t baud, int32_t parity, int32_t bits,
                      int32_t stop, int32_t handshake, int32_t invert,
                      int32_t size);
int32_t hex_uart_configure(int32_t token, int32_t baud, int32_t parity,
                           int32_t bits, int32_t stop, int32_t handshake,
                           int32_t invert, int32_t size);
int32_t hex_uart_close(int32_t token);
int32_t hex_uart_read(int32_t token, uint8_t *buffer, int32_t offset,
                      int32_t count);
int32_t hex_uart_peek(int32_t token, uint8_t *buffer, int32_t offset,
                      int32_t count);
int32_t hex_uart_consume(int32_t token, int32_t count);
int32_t hex_uart_write(int32_t token, const uint8_t *buffer, int32_t offset,
                       int32_t count);
int32_t hex_uart_status(int32_t token,
                        int32_t field); /* 0 RX count, 1 TX busy, 2 drops */
int32_t hex_uart_events(int32_t token, int32_t threshold);
int32_t hex_uart_control(
    int32_t token, int32_t field,
    int32_t value); /* 0 watch byte (0 disables), 1 event reevaluation */
void hex_uart_wait(void);
/* token never reused: late callbacks for closed generations are ignored. */
void hex_uart_rx(int token, int byte, int errors);
enum {
  HEX_UART_FRAME = 1,
  HEX_UART_PARITY = 2,
  HEX_UART_OVERFLOW = 4,
  HEX_UART_DRIVER = 8
};
#if defined(NILFRAMEWORK_STM32)
void hex_stm32_uart_rx_complete(void *handle);
void hex_stm32_uart_error(void *handle);
#endif
#ifdef __cplusplus
}
#endif
#endif
