#ifndef NILFRAMEWORK_UART_INTERNAL_H
#define NILFRAMEWORK_UART_INTERNAL_H
#include "nilframework_uart.h"
#include <stddef.h>
enum {
  UX_ARGUMENT = -2,
  UX_BUSY = -3,
  UX_HANDLE = -4,
  UX_UNSUPPORTED = -6,
  UX_TIMEOUT = -7,
  UX_IO = -8,
  UX_LIMIT = -9,
  UX_CLEANUP = -11
};
typedef struct {
  int baud, parity, bits, stop, handshake, invert, size;
} HexUartSettings;
typedef struct {
  void *queue;
  int token, configured, installed;
  volatile int closing;
  uint8_t byte;
} HexUartState;
int hex_devices_epoch(void);
int hex_devices_pin_allowed(int);
int hex_devices_claim_uart(int);
void hex_devices_release_uart(int);
int hx_uart_route(const HexUartRoute *);
int hx_uart_same(const HexUartRoute *, const HexUartRoute *);
int hx_uart_validate(const HexUartRoute *, const HexUartSettings *);
int hx_uart_open(const HexUartRoute *, HexUartState *, const HexUartSettings *);
int hx_uart_configure(const HexUartRoute *, HexUartState *,
                      const HexUartSettings *);
int hx_uart_close(const HexUartRoute *, HexUartState *);
int hx_uart_write(const HexUartRoute *, HexUartState *, const uint8_t *, int);
int hx_uart_busy(const HexUartRoute *, HexUartState *);
void hx_uart_service(const HexUartRoute *, HexUartState *);
void hx_uart_wait(void);
uintptr_t hx_uart_lock(int isr);
void hx_uart_unlock(uintptr_t, int isr);
void hex_uart_rx_owner(int token, int byte, int errors);
#endif
