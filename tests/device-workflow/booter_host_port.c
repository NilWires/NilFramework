/* Host model of a chip for the bootloader core: Flash in memory with the
 * G4 rule that a 64-bit word is programmed once per erase. */
#include "booter.h"
#define EXPORT __declspec(dllexport)
#define FLASH_BASE 0x08000000u
#define FLASH_BYTES (512u * 1024u)
#define PAGE 2048u
static uint8_t flash[FLASH_BYTES], input[4096], output[4096];
static uint32_t input_count, input_at, output_count, erased_pages, damaged_words, fail_write_at;
static BooterLayout layout = {"nucleo-g491re", "default", 0x479, FLASH_BASE + 16384, FLASH_BASE + FLASH_BYTES, FLASH_BASE + 16384 - PAGE, PAGE};

int bp_getc(void) { return input_at < input_count ? input[input_at++] : -1; }
void bp_putc(uint8_t value) { if (output_count < sizeof output) output[output_count++] = value; }
const uint8_t *bp_flash(uint32_t address) { return flash + (address - FLASH_BASE); }
int bp_erase(uint32_t address)
{
    if (address < layout.record || address >= layout.flash_end || address % PAGE) return -1;
    for (uint32_t index = 0; index < PAGE; index++) flash[address - FLASH_BASE + index] = 0xff;
    erased_pages++;
    return 0;
}
int bp_write(uint32_t address, const uint8_t *data, uint32_t length)
{
    if ((address | length) & 7 || address < layout.record || address + length > layout.flash_end) return -1;
    if (fail_write_at && address <= fail_write_at && fail_write_at < address + length) return -1;
    for (uint32_t offset = 0; offset < length; offset += 8) {
        uint8_t *word = flash + (address - FLASH_BASE + offset);
        int blank = 1;
        for (int index = 0; index < 8; index++) blank &= word[index] == 0xff;
        if (!blank) damaged_words++;
        for (int index = 0; index < 8; index++) word[index] = blank ? data[offset + (uint32_t)index] : 0;
    }
    return 0;
}

EXPORT void model_reset(uint8_t fill)
{
    for (uint32_t index = 0; index < FLASH_BYTES; index++) flash[index] = fill;
    input_count = input_at = output_count = erased_pages = damaged_words = fail_write_at = 0;
}
/* Feed bytes; returns the booter_poll result and the produced output. */
EXPORT int model_send(const uint8_t *data, uint32_t length, uint8_t *reply, uint32_t *reply_length)
{
    input_at = 0;
    input_count = length < sizeof input ? length : sizeof input;
    for (uint32_t index = 0; index < input_count; index++) input[index] = data[index];
    output_count = 0;
    int result = booter_poll(&layout);
    for (uint32_t index = 0; index < output_count; index++) reply[index] = output[index];
    *reply_length = output_count;
    return result;
}
EXPORT uint8_t *model_flash(void) { return flash; }
EXPORT uint32_t model_counter(int which) { return which == 0 ? erased_pages : damaged_words; }
EXPORT void model_fail_write_at(uint32_t address) { fail_write_at = address; }
EXPORT int model_app_valid(void) { return booter_app_valid(&layout); }
EXPORT uint32_t model_crc(const uint8_t *data, uint32_t length) { return booter_crc(data, length, 0xffffffffu); }
