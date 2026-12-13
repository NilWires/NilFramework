#ifndef NILFRAMEWORK_RP2354_H
#define NILFRAMEWORK_RP2354_H

// Generic RP2354A/B bring-up: assumes a 12 MHz crystal, USB and 2 MiB stacked flash.
// No GPIO assignment: this does not describe a confirmed physical board.
// pico_cmake_set PICO_PLATFORM=rp2350
pico_board_cmake_set(PICO_PLATFORM, rp2350)
pico_board_cmake_set_default(PICO_FLASH_SIZE_BYTES, (2 * 1024 * 1024))
#ifndef PICO_FLASH_SIZE_BYTES
#define PICO_FLASH_SIZE_BYTES (2 * 1024 * 1024)
#endif
#define PICO_RP2350_A2_SUPPORTED 1

#endif
