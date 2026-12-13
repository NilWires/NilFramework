#include "nilframework_rp2354_devices.h"
#include "hardware/gpio.h"
#include "hardware/spi.h"
#include "hardware/i2c.h"
#include "pico/error.h"
#include "nilframework_rp2354_async_managed.h"
#include "dma_model.h"
#include <stdalign.h>
#include <limits.h>
#define CHECK(x)                                                                                             \
    do                                                                                                       \
    {                                                                                                        \
        if (!(x)) return __LINE__;                                                                           \
    } while (0)
typedef struct Pin
{
    int function;
    bool output, value, up, down;
} Pin;
static Pin pins[NUM_BANK0_GPIOS];
static uint core, exception;
static int mutations, fault, spi_inits, spi_deinits, i2c_inits, i2c_deinits;
static uint64_t now;
static gpio_irq_callback_t irq_callback;
static uint32_t irq_masks[NUM_BANK0_GPIOS];
static bool interrupts_disabled;
uint32_t save_and_disable_interrupts(void) { uint32_t old=interrupts_disabled; interrupts_disabled=true; return old; }
void restore_interrupts(uint32_t value) { interrupts_disabled=value!=0; }
uint64_t time_us_64(void) { return now; }
void gpio_set_irq_enabled(uint pin,uint32_t events,bool enabled) { if(enabled) irq_masks[pin]|=events; else irq_masks[pin]&=~events; }
void gpio_set_irq_enabled_with_callback(uint pin,uint32_t events,bool enabled,gpio_irq_callback_t callback) { irq_callback=callback; gpio_set_irq_enabled(pin,events,enabled); }

static bool hang_tx, hang_rx, hang_busy, fail_spi_init, fail_i2c_init;
#ifndef HA_SPI_MODEL_WIRE_CAPACITY
#define HA_SPI_MODEL_WIRE_CAPACITY 256
#endif
static uint16_t fifo[2][8], wire[HA_SPI_MODEL_WIRE_CAPACITY], mask;
static unsigned head[2], count[2], wire_count;
static uint last_bits, last_clock, last_i2c_speed;
static int last_cpol, last_cpha, expected_cs = -1, expected_active;
static int write_result = INT_MIN, read_result = INT_MIN, write_calls, read_calls;
static size_t write_size, read_size;
static bool write_nostop, read_nostop;
static uint64_t write_deadline, read_deadline;
static uint8_t written[8];
spi_inst_t mock_spi[2] = {{0}, {1}};
i2c_inst_t mock_i2c[2] = {{0, false}, {1, false}};
uint get_core_num(void) { return core; }
uint __get_current_exception(void) { return exception; }
void tight_loop_contents(void) { now++; }
absolute_time_t make_timeout_time_us(uint64_t us) { return (absolute_time_t){now + us}; }
bool time_reached(absolute_time_t time) { return ++now >= time.value; }
#ifndef HEX_UART_SDK_WAIT
void sleep_ms(uint32_t milliseconds) { now += (uint64_t)milliseconds * 1000; }
#endif
uint32_t clock_get_hz(int clock)
{
    (void)clock;
    return 125000000;
}
void gpio_init(uint pin)
{
    mutations++;
    pins[pin].output = false;
    pins[pin].value = false;
    pins[pin].function = GPIO_FUNC_SIO;
}
void gpio_deinit(uint pin)
{
    mutations++;
    pins[pin].function = GPIO_FUNC_NULL;
}
void gpio_set_dir(uint pin, bool out)
{
    mutations++;
    pins[pin].output = out;
}
void gpio_set_pulls(uint pin, bool up, bool down)
{
    mutations++;
    pins[pin].up = up;
    pins[pin].down = down;
}
void gpio_disable_pulls(uint pin) { gpio_set_pulls(pin, false, false); }
void gpio_put(uint pin, bool value)
{
    mutations++;
    pins[pin].value = value;
}
bool gpio_get(uint pin) { return pins[pin].output ? pins[pin].value : true; }
void gpio_set_function(uint pin, int function)
{
    mutations++;
    pins[pin].function = function;
}
uint spi_init(spi_inst_t *spi, uint clock)
{
    (void)spi;
    spi_inits++;
    count[spi->bus] = head[spi->bus] = 0;
    if (expected_cs >= 0 && pins[expected_cs].value == expected_active) fault = 1;
    return fail_spi_init ? 0 : clock;
}
void spi_deinit(spi_inst_t *spi)
{
    (void)spi;
    spi_deinits++;
    count[spi->bus] = head[spi->bus] = 0;
}
uint spi_set_baudrate(spi_inst_t *spi, uint clock)
{
    (void)spi;
    last_clock = clock;
    return clock;
}
void spi_set_format(spi_inst_t *spi, uint bits, spi_cpol_t cpol, spi_cpha_t cpha, spi_order_t order)
{
    (void)spi;
    last_bits = bits;
    last_cpol = cpol;
    last_cpha = cpha;
    if (order != SPI_MSB_FIRST) fault = 2;
}
bool spi_is_writable(const spi_inst_t *spi)
{
    (void)spi;
    return !hang_tx && count[spi->bus] < 8;
}
bool spi_is_readable(const spi_inst_t *spi)
{
    (void)spi;
    return !hang_rx && count[spi->bus];
}
bool spi_is_busy(const spi_inst_t *spi)
{
    (void)spi;
    return hang_busy;
}
void hex_pico_spi_put(spi_inst_t *spi, uint16_t value)
{
    (void)spi;
    int bus = spi->bus;
    if (count[bus] >= 8 || wire_count >= HA_SPI_MODEL_WIRE_CAPACITY)
    {
        fault = 3;
        return;
    }
    if (expected_cs >= 0 && (!pins[expected_cs].output || pins[expected_cs].value != expected_active))
        fault = 4;
    wire[wire_count++] = value;
    fifo[bus][(head[bus] + count[bus]) % 8] = (uint16_t)(value ^ mask);
    count[bus]++;
}
uint16_t hex_pico_spi_get(spi_inst_t *spi)
{
    (void)spi;
    int bus = spi->bus;
    if (!count[bus])
    {
        fault = 5;
        return 0;
    }
    uint16_t value = fifo[bus][head[bus]];
    head[bus] = (head[bus] + 1) % 8;
    count[bus]--;
    return value;
}
uint i2c_init(i2c_inst_t *i2c, uint speed)
{
    i2c_inits++;
    i2c->restart_on_next = false;
    last_i2c_speed = speed;
    return fail_i2c_init ? 0 : speed;
}
void i2c_deinit(i2c_inst_t *i2c)
{
    i2c_deinits++;
    i2c->restart_on_next = false;
}
uint i2c_set_baudrate(i2c_inst_t *i2c, uint speed)
{
    (void)i2c;
    last_i2c_speed = speed;
    return speed;
}
int i2c_write_blocking_until(i2c_inst_t *i2c, uint8_t address, const uint8_t *data, size_t len, bool nostop,
                             absolute_time_t deadline)
{
    if (!len || address < 8 || address > 0x77) fault = 6;
    write_calls++;
    write_size = len;
    write_nostop = nostop;
    write_deadline = deadline.value;
    for (size_t i = 0; i < len && i < sizeof(written); i++) written[i] = data[i];
    i2c->restart_on_next = nostop;
    now += 5;
    return write_result == INT_MIN ? (int)len : write_result;
}
int i2c_read_blocking_until(i2c_inst_t *i2c, uint8_t address, uint8_t *data, size_t len, bool nostop,
                            absolute_time_t deadline)
{
    if (!len || address < 8 || address > 0x77) fault = 7;
    read_calls++;
    read_size = len;
    read_nostop = nostop;
    read_deadline = deadline.value;
    int result = read_result == INT_MIN ? (int)len : read_result;
    for (int i = 0; i < result && (size_t)i < len; i++) data[i] = (uint8_t)(0x40 + i);
    i2c->restart_on_next = nostop;
    return result;
}
static HexRpDevicesConfig setup(void)
{
    HexRpDevicesConfig c = {0};
    c.allowed_pins = (UINT64_C(1) << NUM_BANK0_GPIOS) - 1;
    c.spi[0] = (HexRpSpiPins){18, 19, 16};
    c.spi[1] = (HexRpSpiPins){10, 11, 8};
    c.i2c[0] = (HexRpI2cPins){4, 5, true};
    c.i2c[1] = (HexRpI2cPins){6, 7, false};
    c.spi_timeout_us = 1000;
    c.i2c_timeout_us = 2000;
    return c;
}
/* root_bridge hooks for running compiled C# against this SDK model and the
 * production adapter instead of the generic device simulator. */
void pico_test_mask(uint16_t value) { mask = value; }
void device_simulator_reset(void)
{
    HexRpDevicesConfig c = setup();
    wire_count = 0;
    fault = 0;
    pico_dma_reset();
    if (hex_rp2354_devices_init(&c) != 0) fault = 8;
}
int device_simulator_finish(void)
{
    return hex_rp2354_async_unbind() != 0 || pico_dma_claimed() || pico_dma_fault() ||
           hex_rp2354_devices_deinit() != 0 || fault;
}
int run_pico_device_tests(void)
{
    HexRpDevicesConfig c = setup();
    uint64_t wait_start=now;
    CHECK(hex_thread_sleep_ms(3)==0 && now-wait_start>=3000);
    CHECK(hex_thread_sleep_ms(0)==0 && hex_thread_sleep_ms(-1)<0);
    uint8_t tx[] = {0xee, 0x12, 0x34, 0xee}, rx[] = {0xcc, 0, 0, 0xcc};
    CHECK(hex_gpio_count() == HEX_RP_NOT_CONFIGURED);
    int before = mutations;
    CHECK(hex_rp2354_devices_init(&c) == 0 && mutations == before);
    CHECK(hex_gpio_count() == NUM_BANK0_GPIOS);
    HexRpDevicesConfig bad = c;
    bad.spi[0].sck = 17;
    CHECK(hex_rp2354_devices_init(&bad) == HEX_RP_ARGUMENT && mutations == before);
    bad = c;
    bad.allowed_pins |= UINT64_C(1) << NUM_BANK0_GPIOS;
    CHECK(hex_rp2354_devices_init(&bad) == HEX_RP_ARGUMENT);
    core = 1;
    CHECK(hex_thread_sleep_ms(1)<0);
    CHECK(hex_gpio_open(2, 3) == HEX_RP_CONTEXT);
    core = 0;
    exception = 16;
    CHECK(hex_thread_sleep_ms(1)<0);
    CHECK(hex_spi_open(0, 17, 1000000, 0, 0, 8, 0, 0) == HEX_RP_CONTEXT);
    exception = 0;
    CHECK(mutations == before);
    for (int mode = 0; mode < 8; mode++)
    {
        CHECK(hex_gpio_open(2, mode) == 0);
        CHECK(hex_gpio_open(2, mode) == HEX_RP_BUSY);
        CHECK(hex_rp2354_devices_deinit() == HEX_RP_BUSY);
        CHECK(pins[2].up == (mode == 2 || mode == 5) && pins[2].down == (mode == 1 || mode == 7));
        CHECK(hex_gpio_write(2, 1) == 0);
        CHECK(pins[2].output == (mode == 3 || mode == 6 || mode == 7));
        CHECK(hex_gpio_write(2, 0) == 0);
        CHECK(pins[2].output == (mode == 3 || mode == 4 || mode == 5));
        CHECK(hex_gpio_mode(2, 3) == 0 && pins[2].output);
        CHECK(hex_gpio_write(2, 1) == 0 && hex_gpio_read(2) == 1);
        CHECK(hex_gpio_close(2) == 0 && !pins[2].output && !pins[2].up && !pins[2].down &&
              pins[2].function == GPIO_FUNC_NULL);
    }
    CHECK(hex_gpio_open(2,2)==0);
    int32_t irq_generation=hex_gpio_irq_configure(2,3),irq_pin,irq_edge,irq_token;
    CHECK(irq_generation>0 && irq_masks[2]==12 && !interrupts_disabled);
    CHECK(hex_gpio_mode(2,3)==HEX_RP_BUSY);
    exception=16; CHECK(hex_gpio_irq_poll(&irq_pin,&irq_edge,&irq_token)==HEX_RP_CONTEXT);
    irq_callback(2,GPIO_IRQ_EDGE_FALL); exception=0;
    CHECK(hex_gpio_irq_poll(&irq_pin,&irq_edge,&irq_token)==1 && irq_pin==2 && irq_edge==2 && irq_token==irq_generation);
    int64_t irq_timestamp=-1;uint64_t saved_now=now;now=123456789;
    irq_callback(2,GPIO_IRQ_EDGE_RISE);now+=1000;
    CHECK(hex_gpio_irq_poll_timed(&irq_pin,&irq_edge,&irq_token,&irq_timestamp)==1 && irq_timestamp==1234567890 && irq_edge==1 && irq_token==irq_generation);
    CHECK(hex_gpio_irq_poll_timed(&irq_pin,&irq_edge,&irq_token,NULL)==HEX_RP_ARGUMENT);now=saved_now;
    for(int i=0;i<40;i++) irq_callback(2,GPIO_IRQ_EDGE_RISE);
    CHECK(hex_gpio_irq_dropped()==8);
    for(int i=0;i<32;i++) CHECK(hex_gpio_irq_poll(&irq_pin,&irq_edge,&irq_token)==1 && irq_edge==1);
    CHECK(hex_gpio_irq_poll(&irq_pin,&irq_edge,&irq_token)==0);
    irq_callback(2,GPIO_IRQ_EDGE_FALL);
    CHECK(hex_gpio_close(2)==0 && irq_masks[2]==0);
    CHECK(hex_gpio_open(2,2)==0 && hex_gpio_irq_configure(2,1)>irq_generation);
    CHECK(hex_gpio_irq_poll(&irq_pin,&irq_edge,&irq_token)==0);
    CHECK(hex_gpio_close(2)==0 && !interrupts_disabled);
    CHECK(hex_gpio_open(NUM_BANK0_GPIOS, 0) == HEX_RP_ARGUMENT);
    CHECK(hex_spi_open(0, 17, 1, 0, 0, 8, 0, 0) == HEX_RP_ARGUMENT);
    CHECK(hex_spi_open(0, 17, 100000000, 0, 0, 8, 0, 0) == HEX_RP_ARGUMENT);
    CHECK(hex_spi_open(0, 17, 1000000, 0, 0, 8, 0, 1) == HEX_RP_UNSUPPORTED);
    CHECK(hex_gpio_open(18, 3) == 0);
    CHECK(hex_spi_open(0, 17, 1000000, 0, 0, 8, 0, 0) == HEX_RP_BUSY);
    CHECK(hex_gpio_close(18) == 0);
    fail_spi_init = true;
    CHECK(hex_spi_open(0, 17, 1000000, 0, 0, 8, 0, 0) == HEX_RP_IO);
    fail_spi_init = false;
    CHECK(hex_gpio_open(18, 0) == 0 && hex_gpio_close(18) == 0);
    int spi = hex_spi_open(0, 17, 1000000, 3, 0, 8, 0, 0);
    CHECK(spi > 0);
    int initialized = spi_inits;
    int other = hex_spi_open(0, 21, 2000000, 0, 0, 16, 1, 0);
    CHECK(other > 0 && spi_inits == initialized);
    CHECK(hex_gpio_open(16, 0) == HEX_RP_BUSY && hex_gpio_open(17, 0) == HEX_RP_BUSY);
    CHECK(hex_spi_open(0, 17, 1000000, 0, 0, 8, 0, 0) == HEX_RP_SPI_DUPLICATE);
    CHECK(hex_rp2354_devices_init(&c) == HEX_RP_BUSY);
    mask = 0xa5;
    expected_cs = 17;
    expected_active = 0;
    wire_count = 0;
    CHECK(hex_spi_transfer(spi, tx, 1, 2, rx, 1, 2, 2, 8) == 0);
    CHECK(rx[0] == 0xcc && rx[1] == (0x12 ^ 0xa5) && rx[2] == (0x34 ^ 0xa5) && rx[3] == 0xcc);
    CHECK(wire_count == 2 && wire[0] == 0x12 && last_bits == 8 && last_cpol == 1 && last_cpha == 1 &&
          last_clock == 1000000 && pins[17].value);
    uint16_t wt[] = {0xabcd, 0x1234}, wr[2] = {0};
    expected_cs = 21;
    expected_active = 1;
    mask = 0xa55a;
    CHECK(hex_spi_transfer(other, wt, 0, 2, wr, 0, 2, 2, 16) == 0 && wr[0] == (0xabcd ^ 0xa55a) &&
          !pins[21].value && last_bits == 16 && last_clock == 2000000);
    CHECK(hex_spi_transfer(spi, tx, 0, 2, tx, 1, 2, 2, 8) == HEX_RP_ARGUMENT);
    CHECK(hex_spi_transfer(spi, NULL, 0, 0, NULL, 0, 0, 2, 8) == 0);
    CHECK(hex_spi_transfer(spi, wt, 0, 1, (uint8_t *)wr + 1, 0, 1, 2, 16) == HEX_RP_ARGUMENT);
    expected_cs = -1;
    CHECK(hex_spi_close(spi) == 0);
    CHECK(hex_gpio_open(18, 0) == HEX_RP_BUSY);
    CHECK(hex_spi_close(other) == 0);
    CHECK(hex_spi_close(other) == HEX_RP_HANDLE && hex_gpio_open(18, 0) == 0 && hex_gpio_close(18) == 0);
    spi = hex_spi_open(0, 17, 1000000, 0, 1, 8, 0, 0);
    CHECK(spi > 0 && spi != other);
    expected_cs = 17;
    expected_active = 0;
    wire_count = 0;
    mask = 1;
    CHECK(hex_spi_transfer(spi, tx, 1, 1, rx, 1, 1, 2, 8) == 0 && wire[0] == 0x48 && rx[1] == (0x12 ^ 0x80));
    mask = 1;
    wire_count = 0;
    CHECK(hex_spi_transfer(spi, wt, 1, 1, wr, 0, 1, 2, 16) == 0 && wire[0] == 0x2c48 &&
          wr[0] == (0x1234 ^ 0x8000));
    hang_rx = true;
    before = spi_deinits;
    CHECK(hex_spi_transfer(spi, tx, 0, 2, rx, 0, 2, 2, 8) == HEX_RP_TIMEOUT && pins[17].value &&
          spi_deinits == before + 1);
    hang_rx = false;
    mask = 0;
    wire_count = 0;
    CHECK(hex_spi_transfer(spi, tx, 0, 2, tx, 0, 2, 2, 8) == 0);
    hang_busy = true;
    CHECK(hex_spi_transfer(spi, tx, 0, 1, rx, 0, 1, 2, 8) == HEX_RP_TIMEOUT && pins[17].value);
    hang_busy = false;
    hang_tx = true;
    CHECK(hex_spi_transfer(spi, tx, 0, 1, rx, 0, 1, 2, 8) == HEX_RP_TIMEOUT && pins[17].value);
    hang_tx = false;
    expected_cs = -1;
    CHECK(hex_spi_close(spi) == 0 && !fault);
    fail_i2c_init = true;
    CHECK(hex_i2c_open(0, 0x30, 1) == HEX_RP_IO);
    fail_i2c_init = false;
    CHECK(hex_gpio_open(4, 0) == 0 && hex_gpio_close(4) == 0);
    int i2c = hex_i2c_open(0, 0x30, 1);
    CHECK(i2c > 0 && pins[4].up && pins[5].up);
    other = hex_i2c_open(0, 0x31, 2);
    CHECK(other > 0);
    CHECK(hex_i2c_open(0, 0x30, 0) == HEX_RP_BUSY && hex_gpio_open(4, 0) == HEX_RP_BUSY);
    CHECK(hex_i2c_open(0, 0, 0) == HEX_RP_ARGUMENT && hex_i2c_open(0, 0x78, 0) == HEX_RP_ARGUMENT);
    int32_t transferred = -1;
    CHECK(hex_i2c_transfer(i2c, tx, 1, 2, rx, 1, 2, 2, &transferred) == 1 && transferred == 4);
    CHECK(write_size == 2 && read_size == 2 && written[0] == tx[1] && write_nostop && !read_nostop &&
          write_deadline == read_deadline && last_i2c_speed == 400000 && rx[1] == 0x40 && rx[2] == 0x41);
    before = write_calls + read_calls;
    CHECK(hex_i2c_transfer(other, NULL, 0, 0, NULL, 0, 0, 2, &transferred) == 1 && transferred == 0 &&
          write_calls + read_calls == before);
    read_result = PICO_ERROR_TIMEOUT;
    before = i2c_deinits;
    CHECK(hex_i2c_transfer(i2c, tx, 0, 2, rx, 0, 2, 2, &transferred) == 2 && transferred == 2 &&
          !mock_i2c[0].restart_on_next && i2c_deinits == before + 1);
    read_result = INT_MIN;
    write_result = PICO_ERROR_GENERIC;
    before = read_calls;
    CHECK(hex_i2c_transfer(i2c, tx, 0, 2, rx, 0, 2, 2, &transferred) == 4 && transferred == 0 &&
          read_calls == before);
    write_result = 1;
    CHECK(hex_i2c_transfer(i2c, tx, 0, 2, rx, 0, 2, 2, &transferred) == 3 && transferred == 1 &&
          read_calls == before);
    write_result = INT_MIN;
    CHECK(hex_i2c_transfer(other, tx, 0, 0, rx, 0, 2, 1, &transferred) == 1 && transferred == 2 &&
          last_i2c_speed == 1000000);
    CHECK(hex_i2c_close(i2c) == 0 && hex_gpio_open(4, 0) == HEX_RP_BUSY);
    CHECK(hex_i2c_close(other) == 0 && !pins[4].up && !pins[5].up && hex_i2c_close(other) == HEX_RP_HANDLE);
    CHECK(hex_rp2354_devices_deinit() == 0 && !fault);
    CHECK(hex_rp2354_devices_init(&c) == 0);
    CHECK(hex_spi_transfer(spi, tx, 0, 1, rx, 0, 1, 2, 8) == HEX_RP_HANDLE);
    c.spi[0] = (HexRpSpiPins){2, 3, 0};
    c.i2c[0] = (HexRpI2cPins){0, 1, false};
    CHECK(hex_rp2354_devices_init(&c) == 0);
    i2c = hex_i2c_open(0, 0x30, 0);
    CHECK(i2c > 0 && hex_spi_open(0, 17, 1000000, 0, 0, 8, 0, 0) == HEX_RP_BUSY);
    CHECK(hex_i2c_close(i2c) == 0);
    c.allowed_pins &= ~(UINT64_C(1) << 20);
    CHECK(hex_rp2354_devices_init(&c) == 0 && !hex_gpio_supported(20, 0));
    c.spi[1] = (HexRpSpiPins){-1, -1, -1};
    CHECK(hex_rp2354_devices_init(&c) == 0 &&
          hex_spi_open(1, 21, 1000000, 0, 0, 8, 0, 0) == HEX_RP_NOT_CONFIGURED);
    c.spi[0].rx = -1;
    CHECK(hex_rp2354_devices_init(&c) == 0);
    CHECK(hex_spi_open(0, 17, 1000000, 0, 0, 8, 0, 0) == HEX_RP_UNSUPPORTED);
    spi = hex_spi_open(0, 17, 1000000, 0, 0, 8, 0, 2);
    CHECK(spi > 0);
    CHECK(hex_spi_transfer(spi, NULL, 0, 0, rx, 0, 1, 1, 8) == HEX_RP_UNSUPPORTED);
    CHECK(hex_spi_transfer(spi, tx, 0, 2, NULL, 0, 0, 0, 8) == 0 && hex_spi_close(spi) == 0);
    int handles[16];
    for (int i = 0; i < 16; i++)
    {
        handles[i] = hex_i2c_open(0, 0x20 + i, 0);
        CHECK(handles[i] > 0);
    }
    CHECK(hex_i2c_open(0, 0x50, 0) == HEX_RP_LIMIT);
    for (int i = 0; i < 16; i++) CHECK(hex_i2c_close(handles[i]) == 0);
#if NUM_BANK0_GPIOS == 48
    CHECK(hex_gpio_open(47, 3) == 0 && hex_gpio_write(47, 1) == 0 && hex_gpio_close(47) == 0);
    c.spi[1] = (HexRpSpiPins){42, 43, 40};
    CHECK(hex_rp2354_devices_init(&c) == 0);
    spi = hex_spi_open(1, 41, 1000000, 0, 0, 8, 0, 0);
    CHECK(spi > 0 && hex_spi_close(spi) == 0);
#endif
    CHECK(hex_rp2354_devices_deinit() == 0 && !fault);
    return 0;
}

bool dma_channel_is_busy(uint channel); /* SDK double: advances modeled DMA. */
static HexRpAsyncResult wait_async(int ticket)
{
    HexRpAsyncResult r = {0};
    for (int i = 0; i < 4000; i++)
    {
        if (hex_rp2354_async_poll(ticket, &r)) return (HexRpAsyncResult){-1, 0, 0};
        if (r.state != HEX_ASYNC_PENDING) return r;
    }
    return (HexRpAsyncResult){-2, 0, 0};
}
int run_pico_async_tests(void)
{
    pico_dma_reset();
    HexRpDevicesConfig c = setup();
    CHECK(hex_rp2354_devices_init(&c) == 0);
    int s = hex_spi_open(0, 17, 1000000, 3, 1, 8, 0, 0), other = hex_spi_open(0, 21, 2000000, 0, 0, 16, 1, 0);
    CHECK(s > 0 && other > 0);
    uint8_t tx[195], rx[195];
    for (int i = 0; i < 195; i++)
    {
        tx[i] = (uint8_t)i;
        rx[i] = 0xcc;
    }
    wire_count = 0;
    mask = 1;
    expected_cs = 17;
    expected_active = 0;
    int t = hex_rp2354_spi_start(s, tx, 1, 193, rx, 1, 193, 2, 8);
    CHECK(t > 0 && pico_dma_claimed() == 2 && !pins[17].value);
    CHECK(rx[1] == 0xcc && wire_count == 0); // Start has not waited for DMA.
    CHECK(hex_spi_close(s) == HEX_RP_BUSY && hex_spi_close(other) == HEX_RP_BUSY);
    CHECK(hex_spi_open(0, 22, 1000000, 0, 0, 8, 0, 0) == HEX_RP_BUSY);
    CHECK(hex_spi_transfer(other, tx, 0, 1, rx, 0, 1, 2, 8) == HEX_RP_BUSY);
    CHECK(hex_rp2354_async_release(t) == HEX_RP_BUSY);
    HexRpAsyncResult r = wait_async(t);
    CHECK(r.state == HEX_ASYNC_COMPLETED && r.result == 0 && r.transferred == 193);
    CHECK(rx[0] == 0xcc && rx[194] == 0xcc && wire_count == 193 && pins[17].value && !pico_dma_claimed());
    for (int i = 1; i < 194; i++) CHECK(rx[i] == (uint8_t)(tx[i] ^ 0x80));
    CHECK(hex_rp2354_async_poll(t, &r) == 0 && r.transferred == 193);
    CHECK(hex_rp2354_async_cancel(t) == 0 && hex_rp2354_async_release(t) == 0 &&
          hex_rp2354_async_poll(t, &r) == HEX_RP_HANDLE);
    CHECK(hex_rp2354_spi_start(s, tx, 0, 2, tx, 1, 2, 2, 8) == HEX_RP_ARGUMENT);
    core = 1;
    CHECK(hex_rp2354_spi_start(s, tx, 0, 1, rx, 0, 1, 2, 8) == HEX_RP_CONTEXT);
    core = 0;
    exception = 16;
    CHECK(hex_rp2354_async_cancel(t) == HEX_RP_CONTEXT);
    exception = 0;
    wire_count = 0;
    rx[0] = 0xcc;
    pico_dma_pause(true);
    t = hex_rp2354_spi_start(s, tx, 0, 8, rx, 0, 8, 2, 8);
    CHECK(t > 0);
    CHECK(hex_rp2354_async_cancel(t) == 0 && !pico_dma_claimed() && pins[17].value && rx[0] == 0xcc);
    CHECK(hex_rp2354_async_poll(t, &r) == 0 && r.state == HEX_ASYNC_CANCELLED &&
          r.result == HEX_RP_CANCELLED);
    CHECK(hex_rp2354_async_cancel(t) == 0 && hex_rp2354_async_release(t) == 0);
    pico_dma_pause(false);
    wire_count = 0;
    t = hex_rp2354_spi_start(s, tx, 0, 1, rx, 0, 1, 2, 8);
    CHECK(t > 0);
    pico_dma_inject_error();
    r = wait_async(t);
    CHECK(r.state == HEX_ASYNC_FAILED && r.result == HEX_RP_IO && !pico_dma_claimed() && pins[17].value);
    CHECK(hex_rp2354_async_release(t) == 0);
    wire_count = 0;
    pico_dma_error_on_completion(true);
    t = hex_rp2354_spi_start(s, tx, 0, 1, rx, 0, 1, 2, 8);
    CHECK(t > 0);
    r = wait_async(t);
    CHECK(r.state == HEX_ASYNC_FAILED && r.result == HEX_RP_IO && r.transferred == 0);
    CHECK(hex_rp2354_async_release(t) == 0);
    pico_dma_error_on_completion(false);
    pico_dma_pause(true);
    t = hex_rp2354_spi_start(s, tx, 0, 1, rx, 0, 1, 2, 8);
    CHECK(t > 0);
    r = wait_async(t);
    CHECK(r.state == HEX_ASYNC_FAILED && r.result == HEX_RP_TIMEOUT && pins[17].value);
    CHECK(hex_rp2354_async_release(t) == 0);
    pico_dma_pause(false);
    /* A transfer the hardware finished before the deadline stays completed
     * even when the owner polls only after the deadline has passed. */
    wire_count = 0;
    rx[0] = 0xcc;
    t = hex_rp2354_spi_start(s, tx, 0, 1, rx, 0, 1, 2, 8);
    CHECK(t > 0);
    for (int i = 0; i < 64; i++)
        for (uint channel = 0; channel < 16; channel++) (void)dma_channel_is_busy(channel);
    now += 600000000ull;
    CHECK(hex_rp2354_async_poll(t, &r) == 0 && r.state == HEX_ASYNC_COMPLETED && r.result == 0 &&
          r.transferred == 1 && rx[0] == (uint8_t)(tx[0] ^ 0x80) && !pico_dma_claimed() && pins[17].value);
    CHECK(hex_rp2354_async_release(t) == 0);
    pico_dma_limit(1);
    int before = mutations;
    CHECK(hex_rp2354_spi_start(s, tx, 0, 1, rx, 0, 1, 2, 8) == HEX_RP_BUSY && !pico_dma_claimed() &&
          mutations == before);
    pico_dma_limit(16);
    int tickets[4];
    for (int i = 0; i < 4; i++)
    {
        tickets[i] = hex_rp2354_spi_start(s, NULL, 0, 0, NULL, 0, 0, 2, 8);
        CHECK(tickets[i] > 0);
    }
    CHECK(!pico_dma_claimed() && hex_rp2354_spi_start(s, NULL, 0, 0, NULL, 0, 0, 2, 8) == HEX_RP_LIMIT);
    for (int i = 0; i < 4; i++) CHECK(hex_rp2354_async_release(tickets[i]) == 0);
    expected_cs = -1;
    CHECK(hex_spi_close(s) == 0 && hex_spi_close(other) == 0);
    int i = hex_i2c_open(0, 0x30, 1);
    CHECK(i > 0);
    t = hex_rp2354_i2c_start(i, tx, 1, 70, rx, 1, 80, 2);
    CHECK(t > 0 && pico_i2c_commands(0) == 0);
    int32_t transferred;
    CHECK(hex_i2c_transfer(i, tx, 0, 1, rx, 0, 1, 2, &transferred) == HEX_RP_BUSY && transferred == 0);
    CHECK(hex_i2c_close(i) == HEX_RP_BUSY);
    r = wait_async(t);
    CHECK(r.state == HEX_ASYNC_COMPLETED && r.result == 1 && r.transferred == 150 && !pico_dma_claimed());
    CHECK(pico_i2c_commands(0) == 150);
    for (uint32_t p = 0; p < 150; p++)
    {
        uint16_t cmd = p < 70 ? tx[p + 1] : 0x100;
        if (p == 70) cmd |= 0x400;
        if (p == 149) cmd |= 0x200;
        CHECK(pico_i2c_command(0, p) == cmd);
    }
    for (int p = 0; p < 80; p++) CHECK(rx[p + 1] == (uint8_t)(0x40 + p));
    CHECK(hex_rp2354_async_release(t) == 0);
    pico_i2c_fault(3, 1);
    t = hex_rp2354_i2c_start(i, tx, 0, 70, rx, 0, 80, 2);
    CHECK(t > 0);
    r = wait_async(t);
    CHECK(r.state == HEX_ASYNC_FAILED && r.result == 4 && r.transferred == 0 && !pico_dma_claimed());
    CHECK(hex_rp2354_async_release(t) == 0);
    pico_i2c_fault(0, 0x1000);
    t = hex_rp2354_i2c_start(i, tx, 0, 1, NULL, 0, 0, 0);
    CHECK(t > 0);
    r = wait_async(t);
    CHECK(r.state == HEX_ASYNC_FAILED && r.result == 0);
    CHECK(hex_rp2354_async_release(t) == 0);
    pico_i2c_fault(-1, 0);
    pico_i2c_hold_stop(true);
    t = hex_rp2354_i2c_start(i, tx, 0, 1, NULL, 0, 0, 0);
    CHECK(t > 0);
    CHECK(hex_rp2354_async_poll(t, &r) == 0 && r.state == HEX_ASYNC_PENDING);
    r = wait_async(t);
    CHECK(r.state == HEX_ASYNC_FAILED && r.result == 2 && r.transferred == 0);
    CHECK(hex_rp2354_async_release(t) == 0);
    pico_i2c_hold_stop(false);
    t = hex_rp2354_i2c_start(i, NULL, 0, 0, rx, 0, 1, 1);
    CHECK(t > 0);
    r = wait_async(t);
    CHECK(r.state == HEX_ASYNC_COMPLETED && r.transferred == 1 && pico_i2c_command(0, 0) == 0x300);
    CHECK(hex_rp2354_async_release(t) == 0 && hex_i2c_close(i) == 0);
    uint64_t delay_start=now;
    CHECK(hex_delay_microseconds(23,1)==0 && now-delay_start>=23);
    CHECK(hex_delay_microseconds(0,0)==0 && hex_delay_microseconds(-1,0)<0 && hex_delay_microseconds(1,2)<0);
    // Independent buses own independent pairs of channels, no global IO lock.
    int devices4[4] = {hex_spi_open(0, 17, 1000000, 0, 0, 8, 0, 0),
                       hex_spi_open(1, 9, 1000000, 0, 0, 8, 0, 0), hex_i2c_open(0, 0x30, 0),
                       hex_i2c_open(1, 0x30, 0)};
    wire_count = 0;
    for (int p = 0; p < 4; p++)
    {
        CHECK(devices4[p] > 0);
        tickets[p] = p < 2 ? hex_rp2354_spi_start(devices4[p], tx, 0, 1, NULL, 0, 0, 0, 8)
                           : hex_rp2354_i2c_start(devices4[p], tx, 0, 1, NULL, 0, 0, 0);
        CHECK(tickets[p] > 0);
    }
    CHECK(pico_dma_claimed() == 8);
    for (int p = 0; p < 4; p++)
    {
        r = wait_async(tickets[p]);
        CHECK(r.state == HEX_ASYNC_COMPLETED);
        CHECK(hex_rp2354_async_release(tickets[p]) == 0);
        CHECK((p < 2 ? hex_spi_close(devices4[p]) : hex_i2c_close(devices4[p])) == 0);
    }
    // Native roots keep arrays alive without managed stack roots across GC.
    /* Static: with the arena on the stack the frame passes the size above which the host compiler
       calls a stack probe, and these models link no compiler runtime. */
    static alignas(max_align_t) unsigned char arena[2048];
    HaContext gc;
    static const HaType bytes = {HA_RUNTIME_ABI, sizeof(HaSequence), 0, NULL, HA_TYPE_VALUE_ARRAY, 1, NULL};
    CHECK(ha_context_init(&gc, arena, sizeof(arena)) == HA_OK && hex_rp2354_async_bind(&gc) == 0);
    HaSequence *w = ha_array_new(&gc, &bytes, 8), *read = ha_array_new(&gc, &bytes, 8);
    CHECK(w && read);
    s = hex_spi_open(0, 17, 1000000, 0, 0, 8, 0, 0);
    CHECK(s > 0);
    wire_count = 0;
    t = hex_managed_spi_start(s, w + 1, 1, 2, read + 1, 1, 2, 2, 8);
    CHECK(t > 0);
    CHECK(hex_rp2354_async_unbind() == HEX_RP_BUSY && hex_managed_async_release(t) == HEX_RP_BUSY);
    CHECK(ha_collect(&gc) == HA_OK);
    HaHeapStats stats;
    CHECK(ha_heap_stats(&gc, &stats) == HA_OK && stats.objects == 2);
    CHECK(hex_managed_spi_start(s, w + 1, 0, 2, read + 1, 0, 2, 2, 8) == HEX_RP_BUSY);
    CHECK(ha_collect(&gc) == HA_OK && ha_heap_stats(&gc, &stats) == HA_OK && stats.objects == 2);
    CHECK(hex_managed_async_cancel(t) == 0 && hex_managed_async_release(t) == 0 && !gc.handles);
    CHECK(ha_collect(&gc) == HA_OK && ha_heap_stats(&gc, &stats) == HA_OK && stats.objects == 0);
    CHECK(hex_rp2354_async_unbind() == 0 && hex_spi_close(s) == 0);
    CHECK(!pico_dma_claimed() && !pico_dma_fault() && !fault && hex_rp2354_devices_deinit() == 0);
    return 0;
}
