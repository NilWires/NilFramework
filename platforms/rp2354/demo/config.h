#ifndef HEX_DEMO_CONFIG_H
#define HEX_DEMO_CONFIG_H
#include "nilframework_rp2354_devices.h"
#ifdef NILFRAMEWORK_GENERATED_BOARD
#include "board_config.h"
#define hex_demo_devices_config hex_board_devices_config
#else
/* Illustrative wiring only. Execution is gated until an actual board is chosen. */
static const HexRpDevicesConfig hex_demo_devices_config = {
    .allowed_pins = (UINT64_C(1) << 2) | (UINT64_C(1) << 4) | (UINT64_C(1) << 5) | (UINT64_C(1) << 16) |
                    (UINT64_C(1) << 17) | (UINT64_C(1) << 18) | (UINT64_C(1) << 19),
    .spi = {{18, 19, 16}, {-1, -1, -1}},
    .i2c = {{4, 5, false}, {-1, -1, false}},
    .spi_timeout_us = 100000,
    .i2c_timeout_us = 100000};
#endif
#endif
