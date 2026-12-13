#include <stdint.h>
#include <stdio.h>
#include "pico/stdlib.h"

extern int32_t ha_entry(void);
volatile int32_t nilframework_last_result;

int32_t board_transform(int32_t value)
{
    // The sample passes 1225. Keep arithmetic representable in native C.
    return value * 3 + 7;
}

void board_report(int32_t value)
{
    nilframework_last_result = value;
    printf("C# -> C report: %ld\r\n", (long)value);
}

int main(void)
{
    stdio_init_all();
    // Repeat so a USB terminal connected after boot still sees the result.
    while (true)
    {
        int32_t result = ha_entry();
        nilframework_last_result = result;
        printf("NilFramework M1: result=%ld expected=3682 %s\r\n",
            (long)result, result == 3682 ? "PASS" : "FAIL");
        sleep_ms(1000);
    }
}
