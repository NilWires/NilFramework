#include "board_config.h"
#include "nilframework_uart.h"
_Static_assert(
    (HEX_BOARD_ALLOWED_PINS & UINT64_C(3)) == 3,
    "UART TX GPIO0 / RX GPIO1 must be allowed by the selected profile");
static const HexUartRoute routes[] = {
    {.unit = 0, .tx = 0, .rx = 1, .rts = -1, .cts = -1}};
const HexUartConfig hex_board_uart_config = {
    .version = 1, .routes = routes, .count = 1};
