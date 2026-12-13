/* NilFramework bootloader core. Portable: the chip is reached only through bp_*.
 *
 * The bootloader speaks the same packet framing as the debug agent and answers
 * the same identity query, so the host asks one question on one port and
 * learns whether an application or the bootloader is running. */
#ifndef NILFRAMEWORK_BOOTER_H
#define NILFRAMEWORK_BOOTER_H
#include <stdint.h>

#define BOOTER_PROTOCOL 1
#define BOOTER_RECORD_MAGIC 0x3142464eu /* "NFB1" */
#define BOOTER_REQUEST 0x4e464254u      /* Left in RAM by an application that asks for the bootloader. */
#define BOOTER_BUILD_ID_BYTES 72

/* Written by the bootloader after it has checked the whole image itself.
 * Without a valid record the application is never entered. */
typedef struct {
    uint32_t magic;
    uint32_t length; /* Bytes from the application base. */
    uint32_t crc;    /* CRC-32/MPEG-2 over those bytes, as in the qCRC packet. */
    uint32_t reserved;
    char build_id[BOOTER_BUILD_ID_BYTES];
} BooterRecord;

typedef struct {
    const char *board_id;
    const char *revision;
    uint32_t chip;        /* Product ID, the same number the chip's own loader reports. */
    uint32_t app_base;
    uint32_t flash_end;   /* One past the last byte an application may use. */
    uint32_t record;      /* Address of the record page. */
    uint32_t page_bytes;
} BooterLayout;

/* Port interface. Addresses are absolute. */
int bp_getc(void);                                   /* One byte, or -1 when none is waiting. */
void bp_putc(uint8_t value);
const uint8_t *bp_flash(uint32_t address);           /* Readable view of Flash. */
int bp_erase(uint32_t address);                      /* One page; 0 on success. */
int bp_write(uint32_t address, const uint8_t *data, uint32_t length); /* Whole 8-byte words; 0 on success. */

uint32_t booter_crc(const uint8_t *data, uint32_t length, uint32_t crc);
/* 1 when the record describes the image that is in Flash right now. */
int booter_app_valid(const BooterLayout *layout);
/* Handle every byte that is waiting. Returns 1 when the host asked to start
 * the application (the caller restarts), 0 when the input ran dry. */
int booter_poll(const BooterLayout *layout);
#endif
