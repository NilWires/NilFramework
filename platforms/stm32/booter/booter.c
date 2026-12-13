#include "booter.h"
#include <stddef.h>

#define PACKET_BYTES 1100
static uint8_t packet[PACKET_BYTES];
static char reply[640];
static const char digits[] = "0123456789abcdef";

uint32_t booter_crc(const uint8_t *data, uint32_t length, uint32_t crc)
{
    /* CRC-32/MPEG-2 (the qCRC polynomial), four bits at a time. */
    static const uint32_t table[16] = {
        0x00000000u, 0x04c11db7u, 0x09823b6eu, 0x0d4326d9u, 0x130476dcu, 0x17c56b6bu, 0x1a864db2u, 0x1e475005u,
        0x2608edb8u, 0x22c9f00fu, 0x2f8ad6d6u, 0x2b4bcb61u, 0x350c9b64u, 0x31cd86d3u, 0x3c8ea00au, 0x384fbdbdu};
    while (length--) {
        crc ^= (uint32_t)*data++ << 24;
        crc = crc << 4 ^ table[crc >> 28];
        crc = crc << 4 ^ table[crc >> 28];
    }
    return crc;
}

static const BooterRecord *record_of(const BooterLayout *layout)
{
    return (const BooterRecord *)(const void *)bp_flash(layout->record);
}

static int record_plausible(const BooterLayout *layout)
{
    const BooterRecord *record = record_of(layout);
    return record->magic == BOOTER_RECORD_MAGIC && record->length >= 8 &&
           record->length <= layout->flash_end - layout->app_base;
}

int booter_app_valid(const BooterLayout *layout)
{
    const BooterRecord *record = record_of(layout);
    if (!record_plausible(layout)) return 0;
    return booter_crc(bp_flash(layout->app_base), record->length, 0xffffffffu) == record->crc;
}

static int hex_value(uint8_t c)
{
    if (c >= '0' && c <= '9') return c - '0';
    if (c >= 'a' && c <= 'f') return c - 'a' + 10;
    if (c >= 'A' && c <= 'F') return c - 'A' + 10;
    return -1;
}

/* Parse a hexadecimal number ending at `stop`; advances *at past the stop byte. */
static int number(const uint8_t *data, uint32_t length, uint32_t *at, uint8_t stop, uint32_t *value)
{
    uint32_t result = 0, count = 0;
    while (*at < length && data[*at] != stop) {
        int digit = hex_value(data[*at]);
        if (digit < 0 || count++ >= 8) return 0;
        result = result << 4 | (uint32_t)digit;
        (*at)++;
    }
    if (!count) return 0;
    if (stop) {
        if (*at >= length) return 0;
        (*at)++;
    } else if (*at != length) return 0;
    *value = result;
    return 1;
}

static int starts(const uint8_t *data, uint32_t length, const char *text, uint32_t *at)
{
    uint32_t count = 0;
    while (text[count]) {
        if (count >= length || data[count] != (uint8_t)text[count]) return 0;
        count++;
    }
    *at = count;
    return 1;
}

static void send(const char *body)
{
    uint8_t sum = 0;
    bp_putc('$');
    for (; *body; body++) {
        bp_putc((uint8_t)*body);
        sum = (uint8_t)(sum + (uint8_t)*body);
    }
    bp_putc('#');
    bp_putc((uint8_t)digits[sum >> 4]);
    bp_putc((uint8_t)digits[sum & 15]);
}

static char *put_hex_text(char *out, const char *text)
{
    for (; *text; text++) {
        *out++ = digits[(uint8_t)*text >> 4];
        *out++ = digits[(uint8_t)*text & 15];
    }
    return out;
}

static char *put_hex_number(char *out, uint32_t value)
{
    char text[11];
    int count = 0;
    do { text[count++] = (char)('0' + value % 10); value /= 10; } while (value);
    while (count) {
        char c = text[--count];
        *out++ = digits[(uint8_t)c >> 4];
        *out++ = digits[(uint8_t)c & 15];
    }
    return out;
}

static int text_safe(const char *text, uint32_t limit)
{
    /* Identity strings go into JSON unescaped; accept only plain identifiers. */
    uint32_t count = 0;
    for (; text[count]; count++) {
        char c = text[count];
        int ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '-' || c == '_' || c == '.';
        if (!ok || count >= limit) return 0;
    }
    return count > 0;
}

static void send_info(const BooterLayout *layout)
{
    const BooterRecord *record = record_of(layout);
    int plausible = record_plausible(layout), valid = plausible && booter_app_valid(layout);
    char build[BOOTER_BUILD_ID_BYTES + 1];
    uint32_t count = 0;
    if (valid)
        for (; count < BOOTER_BUILD_ID_BYTES && record->build_id[count]; count++) build[count] = record->build_id[count];
    build[count] = 0;
    char *out = reply;
    out = put_hex_text(out, "{\"format\":1,\"mode\":\"booter\",\"protocol\":");
    out = put_hex_number(out, BOOTER_PROTOCOL);
    out = put_hex_text(out, ",\"boardId\":\"");
    out = put_hex_text(out, layout->board_id);
    out = put_hex_text(out, "\",\"revision\":\"");
    out = put_hex_text(out, layout->revision);
    out = put_hex_text(out, "\",\"chip\":");
    out = put_hex_number(out, layout->chip);
    out = put_hex_text(out, ",\"appBase\":");
    out = put_hex_number(out, layout->app_base);
    out = put_hex_text(out, ",\"flashEnd\":");
    out = put_hex_number(out, layout->flash_end);
    out = put_hex_text(out, ",\"pageBytes\":");
    out = put_hex_number(out, layout->page_bytes);
    out = put_hex_text(out, ",\"app\":\"");
    out = put_hex_text(out, valid ? "valid" : plausible ? "corrupt" : "none");
    out = put_hex_text(out, "\",\"buildId\":\"");
    if (text_safe(build, BOOTER_BUILD_ID_BYTES)) out = put_hex_text(out, build);
    out = put_hex_text(out, "\"}");
    *out = 0;
    send(reply);
}

static int inside_app(const BooterLayout *layout, uint32_t address, uint32_t length)
{
    return address >= layout->app_base && address <= layout->flash_end && length <= layout->flash_end - address;
}

static int forget_app(const BooterLayout *layout)
{
    /* An image that is being replaced must not be started if the load stops half way. */
    if (record_of(layout)->magic == 0xffffffffu) return 0;
    return bp_erase(layout->record);
}

static const char *erase(const BooterLayout *layout, const uint8_t *data, uint32_t length, uint32_t at)
{
    uint32_t address, bytes;
    if (!number(data, length, &at, ',', &address) || !number(data, length, &at, 0, &bytes)) return "E01";
    if (!bytes || address % layout->page_bytes || bytes % layout->page_bytes || !inside_app(layout, address, bytes)) return "E02";
    if (forget_app(layout)) return "E04";
    for (uint32_t offset = 0; offset < bytes; offset += layout->page_bytes)
        if (bp_erase(address + offset)) return "E04";
    return "OK";
}

static const char *write(const BooterLayout *layout, uint8_t *data, uint32_t length, uint32_t at)
{
    uint32_t address;
    if (!number(data, length, &at, ':', &address)) return "E01";
    uint8_t *body = data + at;
    uint32_t bytes = length - at;
    if (!bytes || bytes % 8 || address % 8 || !inside_app(layout, address, bytes)) return "E02";
    if (record_of(layout)->magic != 0xffffffffu) return "E03"; /* Erase first. */
    return bp_write(address, body, bytes) ? "E04" : "OK";
}

static const char *commit(const BooterLayout *layout, const uint8_t *data, uint32_t length, uint32_t at)
{
    static BooterRecord record; /* Zeroed padding included; lives in RAM until written. */
    uint32_t bytes, crc, count = 0;
    if (!number(data, length, &at, ',', &bytes) || !number(data, length, &at, ',', &crc)) return "E01";
    if (bytes < 8 || !inside_app(layout, layout->app_base, bytes)) return "E02";
    for (uint32_t index = 0; index < sizeof record.build_id; index++) record.build_id[index] = 0;
    for (; at < length; at++, count++) {
        uint8_t c = data[at];
        int ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '-' || c == '_' || c == '.';
        if (!ok || count >= BOOTER_BUILD_ID_BYTES - 1) return "E01";
        record.build_id[count] = (char)c;
    }
    /* The bootloader trusts its own reading of Flash, not the host's claim. */
    if (booter_crc(bp_flash(layout->app_base), bytes, 0xffffffffu) != crc) return "E05";
    record.magic = BOOTER_RECORD_MAGIC;
    record.length = bytes;
    record.crc = crc;
    record.reserved = 0xffffffffu;
    if (forget_app(layout) || bp_write(layout->record, (const uint8_t *)&record, sizeof record)) return "E04";
    return booter_app_valid(layout) ? "OK" : "E05";
}

static const char *checksum(const BooterLayout *layout, const uint8_t *data, uint32_t length, uint32_t at)
{
    static char text[10];
    uint32_t address, bytes;
    if (!number(data, length, &at, ',', &address) || !number(data, length, &at, 0, &bytes)) return "E01";
    if (!bytes || !inside_app(layout, address, bytes)) return "E02";
    uint32_t crc = booter_crc(bp_flash(address), bytes, 0xffffffffu);
    text[0] = 'C';
    for (int index = 0; index < 8; index++) text[1 + index] = digits[crc >> (28 - 4 * index) & 15];
    text[9] = 0;
    return text;
}

/* Returns 1 when the host asked for a restart. */
static int handle(const BooterLayout *layout, uint8_t *data, uint32_t length)
{
    uint32_t at;
    if (starts(data, length, "qNilFrameworkInfo", &at) && at == length) send_info(layout);
    else if (starts(data, length, "vFlashErase:", &at)) send(erase(layout, data, length, at));
    else if (starts(data, length, "vFlashWrite:", &at)) send(write(layout, data, length, at));
    else if (starts(data, length, "qCRC:", &at)) send(checksum(layout, data, length, at));
    else if (starts(data, length, "vNfCommit:", &at)) send(commit(layout, data, length, at));
    else if (starts(data, length, "vNfRun", &at) && at == length) {
        if (!booter_app_valid(layout)) send("E03");
        else { send("OK"); return 1; }
    }
    /* Already here: an application would restart into the bootloader on this request. */
    else if (starts(data, length, "qRcmd,68612d6c6f61646572", &at) && at == length) send("OK");
    else if (length == 1 && data[0] == 'D') send("OK");
    else send("");
    return 0;
}

int booter_poll(const BooterLayout *layout)
{
    static uint32_t length;
    static uint8_t sum;
    static int state, escaped, high; /* state: 0 idle, 1 body, 2 and 3 checksum digits */
    for (;;) {
        int byte = bp_getc();
        if (byte < 0) return 0;
        if (byte == '$' && state != 1) { state = 1; length = 0; sum = 0; escaped = 0; continue; }
        if (state == 0) continue;
        if (state == 1) {
            if (byte == '#') { state = 2; continue; }
            sum = (uint8_t)(sum + byte);
            if (byte == 0x7d && !escaped) { escaped = 1; continue; }
            if (escaped) { byte ^= 0x20; escaped = 0; }
            if (length >= PACKET_BYTES) { state = 0; bp_putc('-'); continue; }
            packet[length++] = (uint8_t)byte;
            continue;
        }
        if (state == 2) { high = hex_value((uint8_t)byte); state = 3; continue; }
        state = 0;
        int low = hex_value((uint8_t)byte);
        if (high < 0 || low < 0 || (uint8_t)(high << 4 | low) != sum || escaped) { bp_putc('-'); continue; }
        bp_putc('+');
        if (handle(layout, packet, length)) return 1;
    }
}
