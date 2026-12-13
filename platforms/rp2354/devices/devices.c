#include "nilframework_rp2354_devices.h"
#include "../../../debugger/agent/native_points.h"
#include "devices_internal.h"
#include "hardware/gpio.h"
#include "hardware/sync.h"
#include "../../../framework/native/nilframework_irq_queue.h"
#include "hardware/spi.h"
#include "hardware/i2c.h"
#include "hardware/clocks.h"
#include "pico.h"
#include "pico/time.h"
#include "pico/error.h"
#include "nilframework_pico_spi_io.h"
#include <limits.h>
#include <stddef.h>

enum
{
    FREE,
    GPIO,
    SPI_SIGNAL,
    I2C_SIGNAL,
    CHIP_SELECT,
    ANALOG,
    UART,
    BORROWED_GPIO,
    MAX_DEVICES = 16
};
typedef struct Device
{
    int32_t token, kind, bus, address, clock, mode, flow, active, configuration;
} Device;
typedef struct Bus
{
    unsigned refs;
    bool initialized;
    bool async_busy;
} Bus;
static HexRpDevicesConfig config;
static bool configured;
static uint8_t roles[NUM_BANK0_GPIOS], modes[NUM_BANK0_GPIOS], latches[NUM_BANK0_GPIOS];
static Device devices[MAX_DEVICES];
static Bus spi_buses[2], i2c_buses[2];
static HexIrqQueue irq_queue;
static uint32_t next_token = 1; /* Never reset/reuse a published handle. */
static int analog_epoch;

static bool context(void) { return get_core_num() == 0 && __get_current_exception() == 0; }
static int32_t ready(void) { return !context() ? HEX_RP_CONTEXT : !configured ? HEX_RP_NOT_CONFIGURED : 0; }
static bool allowed_in(const HexRpDevicesConfig *c, int pin)
{
    return pin >= 0 && (unsigned)pin < NUM_BANK0_GPIOS && ((c->allowed_pins >> pin) & 1u);
}
static bool allowed(int pin) { return allowed_in(&config, pin); }
int32_t hex_spi_info(int32_t bus,int32_t field){
 int e=ready();if(e<0)return e;
 if(bus<0 || bus>=2 || field<0 || field>1)return HEX_RP_ARGUMENT;
 if(config.spi[bus].sck<0)return HEX_RP_UNSUPPORTED;
 uint32_t hz=clock_get_hz(clk_peri)/(field?2u:254u*256u);
 return hz>0 && hz<=INT32_MAX?(int32_t)hz:HEX_RP_UNSUPPORTED;
}
static bool spi_pin(const HexRpDevicesConfig *c, int pin, int bus, int function)
{
    return allowed_in(c, pin) && ((pin >> 3) & 1) == bus && (pin & 3) == function;
}
static bool i2c_pin(const HexRpDevicesConfig *c, int pin, int bus, int function)
{
    return allowed_in(c, pin) && ((pin >> 1) & 1) == bus && (pin & 1) == function;
}
static bool occupied(void)
{
    for (unsigned i = 0; i < NUM_BANK0_GPIOS; i++)
        if (roles[i]) return true;
    return false;
}
int32_t hex_rp2354_devices_init(const HexRpDevicesConfig *c)
{
    if (!context()) return HEX_RP_CONTEXT;
    if (occupied()) return HEX_RP_BUSY;
    if (!c || (c->allowed_pins >> NUM_BANK0_GPIOS) || !c->spi_timeout_us || !c->i2c_timeout_us)
        return HEX_RP_ARGUMENT;
    for (int bus = 0; bus < 2; bus++)
    {
        const HexRpSpiPins *s = &c->spi[bus];
        const HexRpI2cPins *i = &c->i2c[bus];
        if (s->sck != -1 || s->tx != -1 || s->rx != -1)
            if (!spi_pin(c, s->sck, bus, 2) || !spi_pin(c, s->tx, bus, 3) ||
                (s->rx != -1 && !spi_pin(c, s->rx, bus, 0)))
                return HEX_RP_ARGUMENT;
        if (i->sda != -1 || i->scl != -1)
            if (!i2c_pin(c, i->sda, bus, 0) || !i2c_pin(c, i->scl, bus, 1)) return HEX_RP_ARGUMENT;
    }
    if(analog_epoch==INT_MAX)return HEX_RP_LIMIT;
    config = *c;
    analog_epoch++;
    configured = true;
    return 0;
}
int32_t hex_rp2354_devices_deinit(void)
{
    int result = ready();
    if (result) return result;
    if (occupied()) return HEX_RP_BUSY;
    configured = false;
    return 0;
}
static void release(int pin)
{
    gpio_set_dir((uint)pin, GPIO_IN);
    gpio_disable_pulls((uint)pin);
    gpio_deinit((uint)pin);
    roles[pin] = FREE;
}
int hex_devices_epoch(void){int e=ready();return e<0?e:analog_epoch;}
int hex_devices_pin_allowed(int pin){int e=ready();return e<0?e:allowed(pin);}
int hex_devices_claim_analog(int pin){int e=ready();if(e<0)return e;if(!allowed(pin))return HEX_RP_ARGUMENT;if(roles[pin])return HEX_RP_BUSY;roles[pin]=ANALOG;return 0;}
void hex_devices_release_analog(int pin){if(pin>=0&&(unsigned)pin<NUM_BANK0_GPIOS&&roles[pin]==ANALOG)roles[pin]=FREE;}
int hex_devices_borrow_gpio_input(int pin){int e=ready();if(e<0)return e;if(!allowed(pin))return HEX_RP_ARGUMENT;if(roles[pin]!=GPIO || modes[pin]>2 || irq_queue.mask[pin])return HEX_RP_BUSY;roles[pin]=BORROWED_GPIO;return 0;}
int hex_devices_release_gpio_input(int pin){int e=ready();if(e<0)return e;if(!allowed(pin))return HEX_RP_ARGUMENT;if(roles[pin]!=BORROWED_GPIO)return HEX_RP_HANDLE;roles[pin]=GPIO;return 0;}
int hex_devices_claim_uart(int pin){int e=ready();if(e<0)return e;if(!allowed(pin))return HEX_RP_ARGUMENT;if(roles[pin])return HEX_RP_BUSY;roles[pin]=UART;return 0;}
void hex_devices_release_uart(int pin){if(pin>=0&&(unsigned)pin<NUM_BANK0_GPIOS&&roles[pin]==UART)roles[pin]=FREE;}
static void gpio_apply(int pin)
{
    int mode = modes[pin], value = latches[pin];
    gpio_set_dir((uint)pin, GPIO_IN);
    gpio_set_pulls((uint)pin, mode == 2 || mode == 5, mode == 1 || mode == 7);
    gpio_put((uint)pin, mode == 4 || mode == 5 ? 0 : mode == 6 || mode == 7 ? 1 : value);
    bool output = mode == 3 || ((mode == 4 || mode == 5) && !value) || ((mode == 6 || mode == 7) && value);
    gpio_set_dir((uint)pin, output);
}
int32_t hex_gpio_count(void)
{
    int result = ready();
    HA_USB_NATIVE_POINT(ha_np_hex_gpio_count_ready);
    return result ? result : (int32_t)NUM_BANK0_GPIOS;
}
int32_t hex_gpio_supported(int32_t pin, int32_t mode)
{
    int result = ready();
    HA_USB_NATIVE_POINT(ha_np_hex_gpio_supported_ready);
    return result ? result : allowed(pin) && mode >= 0 && mode <= 7;
}
int32_t hex_gpio_open(int32_t pin, int32_t mode)
{
    int result = ready();
    HA_USB_NATIVE_POINT(ha_np_hex_gpio_open_ready);
    if (result) return result;
    if (!allowed(pin) || mode < 0 || mode > 7) return HEX_RP_ARGUMENT;
    if (roles[pin]) return HEX_RP_BUSY;
    roles[pin] = GPIO;
    modes[pin] = (uint8_t)mode;
    latches[pin] = 0;
    gpio_init((uint)pin);
    gpio_apply(pin);
    return 0;
}
int32_t hex_gpio_close(int32_t pin)
{
    int result = ready();
    HA_USB_NATIVE_POINT(ha_np_hex_gpio_close_ready);
    if (result) return result;
    if (!allowed(pin) || roles[pin] != GPIO) return HEX_RP_HANDLE;
    (void)hex_gpio_irq_configure(pin,0);
    release(pin);
    return 0;
}
int32_t hex_gpio_mode(int32_t pin, int32_t mode)
{
    int result = ready();
    HA_USB_NATIVE_POINT(ha_np_hex_gpio_mode_ready);
    if (result) return result;
    if (!allowed(pin) || mode < 0 || mode > 7) return HEX_RP_ARGUMENT;
    if (roles[pin] != GPIO) return HEX_RP_HANDLE;
    if (irq_queue.mask[pin] && mode>2) return HEX_RP_BUSY;
    modes[pin] = (uint8_t)mode;
    gpio_apply(pin);
    return 0;
}
int32_t hex_gpio_read(int32_t pin)
{
    int result = ready();
    HA_USB_NATIVE_POINT(ha_np_hex_gpio_read_ready);
    if (result) return result;
    if (!allowed(pin) || (roles[pin] != GPIO && roles[pin] != BORROWED_GPIO)) return HEX_RP_HANDLE;
    return gpio_get((uint)pin) ? 1 : 0;
}
int32_t hex_gpio_write(int32_t pin, int32_t value)
{
    int result = ready();
    HA_USB_NATIVE_POINT(ha_np_hex_gpio_write_ready);
    if (result) return result;
    if (!allowed(pin) || roles[pin] != GPIO) return HEX_RP_HANDLE;
    latches[pin] = value != 0;
    HA_USB_NATIVE_POINT(ha_np_hex_gpio_write_validated);
    if (modes[pin] >= 4)
        gpio_apply(pin);
    else
        gpio_put((uint)pin, value != 0);
    HA_USB_NATIVE_POINT(ha_np_hex_gpio_write_done);
    return 0;
}
static Device *find(int token, int kind)
{
    for (int i = 0; i < MAX_DEVICES; i++)
        if (devices[i].token == token && token > 0 && devices[i].kind == kind) return &devices[i];
    return NULL;
}
static Device *available_slot(void)
{
    for (int i = 0; i < MAX_DEVICES; i++)
        if (!devices[i].token) return &devices[i];
    return NULL;
}
static bool duplicate(int kind, int bus, int address)
{
    for (int i = 0; i < MAX_DEVICES; i++)
        if (devices[i].token && devices[i].kind == kind && devices[i].bus == bus &&
            devices[i].address == address)
            return true;
    return false;
}
static bool clock_valid(int clock)
{
    uint32_t hz = clock_get_hz(clk_peri);
    return clock > 0 && (uint32_t)clock <= hz / 2 && (uint64_t)hz < UINT64_C(254) * 256 * (uint32_t)clock;
}
static spi_inst_t *spi_instance(int bus) { return bus ? spi1 : spi0; }
static i2c_inst_t *i2c_instance(int bus) { return bus ? i2c1 : i2c0; }
static void spi_release_pins(int bus)
{
    HexRpSpiPins *s = &config.spi[bus];
    release(s->sck);
    release(s->tx);
    if (s->rx >= 0) release(s->rx);
}
static void spi_format(Device *d, int bits)
{
    spi_set_format(spi_instance(d->bus), (uint)bits, (spi_cpol_t)((d->mode >> 1) & 1),
                   (spi_cpha_t)(d->mode & 1), SPI_MSB_FIRST);
}
int32_t hex_spi_open(int32_t bus, int32_t cs, int32_t clock, int32_t mode, int32_t flow, int32_t bits,
                     int32_t active, int32_t configuration)
{
    int result = ready();
    HA_USB_NATIVE_POINT(ha_np_hex_spi_open_ready);
    if (result) return result;
    if (bus < 0 || bus > 1 || (cs != -1 && !allowed(cs)) || mode < 0 || mode > 3 || flow < 0 || flow > 1 ||
        (bits != 8 && bits != 16) || active < 0 || active > 1 || configuration < 0 || configuration > 2 ||
        !clock_valid(clock))
        return HEX_RP_ARGUMENT;
    HexRpSpiPins *s = &config.spi[bus];
    Bus *state = &spi_buses[bus];
    if (duplicate(1, bus, cs)) return HEX_RP_SPI_DUPLICATE;
    if (state->async_busy) return HEX_RP_BUSY;
    if (s->sck < 0) return HEX_RP_NOT_CONFIGURED;
    if (configuration == 1 || (configuration == 0 && s->rx < 0)) return HEX_RP_UNSUPPORTED;
    if (cs >= 0 && (roles[cs] || cs == s->sck || cs == s->tx || cs == s->rx))
        return HEX_RP_BUSY;
    if (!state->refs && (roles[s->sck] || roles[s->tx] || (s->rx >= 0 && roles[s->rx]))) return HEX_RP_BUSY;
    Device *slot = available_slot();
    if (!slot || next_token > INT32_MAX) return HEX_RP_LIMIT;
    Device value = {(int32_t)next_token++, 1, bus, cs, clock, mode, flow, active, configuration};
    if (cs >= 0)
    {
        roles[cs] = CHIP_SELECT;
        gpio_init((uint)cs);
        gpio_put((uint)cs, !active);
        gpio_set_dir((uint)cs, GPIO_OUT);
    }
    if (!state->refs)
    {
        roles[s->sck] = roles[s->tx] = SPI_SIGNAL;
        if (s->rx >= 0) roles[s->rx] = SPI_SIGNAL;
        if (!spi_init(spi_instance(bus), (uint)clock))
        {
            spi_deinit(spi_instance(bus));
            spi_release_pins(bus);
            if (cs >= 0) release(cs);
            return HEX_RP_IO;
        }
        spi_format(&value, bits);
        gpio_set_function((uint)s->sck, GPIO_FUNC_SPI);
        gpio_set_function((uint)s->tx, GPIO_FUNC_SPI);
        if (s->rx >= 0) gpio_set_function((uint)s->rx, GPIO_FUNC_SPI);
        state->initialized = true;
    }
    *slot = value;
    state->refs++;
    return slot->token;
}
int32_t hex_spi_close(int32_t handle)
{
    int result = ready();
    HA_USB_NATIVE_POINT(ha_np_hex_spi_close_ready);
    if (result) return result;
    Device *d = find(handle, 1);
    if (!d) return HEX_RP_HANDLE;
    if (spi_buses[d->bus].async_busy) return HEX_RP_BUSY;
    if (d->address >= 0)
    {
        gpio_put((uint)d->address, !d->active);
        release(d->address);
    }
    Bus *state = &spi_buses[d->bus];
    if (!--state->refs)
    {
        spi_deinit(spi_instance(d->bus));
        spi_release_pins(d->bus);
        state->initialized = false;
    }
    d->token = 0;
    return 0;
}
static bool slice(const void *pointer, int32_t offset, int32_t count, unsigned width, uintptr_t *address)
{
    if (offset < 0 || count < 0 || (!pointer && count) || (uintptr_t)pointer % width) return false;
    uint64_t start = (uint64_t)(uint32_t)offset * width, bytes = (uint64_t)(uint32_t)count * width;
    if (start > UINTPTR_MAX - (uintptr_t)pointer ||
        bytes > UINTPTR_MAX - ((uintptr_t)pointer + (uintptr_t)start))
        return false;
    *address = (uintptr_t)pointer + (uintptr_t)start;
    return true;
}
static uint16_t reverse(uint16_t value, int bits)
{
    uint16_t result = 0;
    for (int i = 0; i < bits; i++)
    {
        result = (uint16_t)((result << 1) | (value & 1u));
        value >>= 1;
    }
    return result;
}
static bool spi_reset(Device *d, int bits)
{
    spi_deinit(spi_instance(d->bus));
    bool success = spi_init(spi_instance(d->bus), (uint)d->clock) != 0;
    if (success) spi_format(d, bits);
    spi_buses[d->bus].initialized = success;
    return success;
}
int32_t hex_spi_transfer(int32_t handle, const void *write, int32_t wo, int32_t wc, void *read, int32_t ro,
                         int32_t rc, int32_t operation, int32_t bits)
{
    int result = ready();
    HA_USB_NATIVE_POINT(ha_np_hex_spi_transfer_ready);
    if (result) return result;
    Device *d = find(handle, 1);
    if (!d) return HEX_RP_HANDLE;
    if (spi_buses[d->bus].async_busy) return HEX_RP_BUSY;
    uintptr_t tx, rx;
    unsigned width = bits == 16 ? 2u : 1u;
    if ((bits != 8 && bits != 16) || operation < 0 || operation > 2 || !slice(write, wo, wc, width, &tx) ||
        !slice(read, ro, rc, width, &rx) || (operation == 0 && rc) || (operation == 1 && wc) ||
        (operation == 2 && wc != rc))
        return HEX_RP_ARGUMENT;
    if ((operation == 2 && d->configuration != 0) || (operation == 1 && d->configuration == 2))
        return HEX_RP_UNSUPPORTED;
    size_t tx_bytes = (size_t)wc * width, rx_bytes = (size_t)rc * width;
    if (tx_bytes && rx_bytes && tx != rx && tx < rx + rx_bytes && rx < tx + tx_bytes) return HEX_RP_ARGUMENT;
    uint32_t length = (uint32_t)(wc ? wc : rc);
    if (!length) return 0;
    if (!clock_valid(d->clock)) return HEX_RP_ARGUMENT;
    if (!spi_buses[d->bus].initialized && !spi_reset(d, bits)) return HEX_RP_IO;
    spi_inst_t *spi = spi_instance(d->bus);
    spi_set_baudrate(spi, (uint)d->clock);
    spi_format(d, bits);
    absolute_time_t deadline = make_timeout_time_us(config.spi_timeout_us);
    while (spi_is_readable(spi))
    {
        (void)hex_pico_spi_get(spi);
        if (time_reached(deadline))
        {
            spi_reset(d, bits);
            return HEX_RP_TIMEOUT;
        }
    }
    if (d->address >= 0) gpio_put((uint)d->address, d->active);
    uint32_t sent = 0, received = 0;
    while (received < length)
    {
        if (sent < length && sent - received < 8 && spi_is_writable(spi))
        {
            uint16_t value = operation == 1 ? 0
                             : bits == 8    ? ((const uint8_t *)tx)[sent]
                                            : ((const uint16_t *)tx)[sent];
            hex_pico_spi_put(spi, d->flow ? reverse(value, bits) : value);
            sent++;
        }
        if (received < sent && spi_is_readable(spi))
        {
            uint16_t value = hex_pico_spi_get(spi);
            if (d->flow) value = reverse(value, bits);
            if (operation != 0)
            {
                if (bits == 8)
                    ((uint8_t *)rx)[received] = (uint8_t)value;
                else
                    ((uint16_t *)rx)[received] = value;
            }
            received++;
        }
        if (time_reached(deadline))
        {
            result = HEX_RP_TIMEOUT;
            break;
        }
        tight_loop_contents();
    }
    while (!result && spi_is_busy(spi))
    {
        if (time_reached(deadline)) result = HEX_RP_TIMEOUT;
        tight_loop_contents();
    }
    if (d->address >= 0) gpio_put((uint)d->address, !d->active);
    if (result) spi_reset(d, bits);
    return result;
}
static uint32_t speed_hz(int speed) { return speed == 0 ? 100000u : speed == 1 ? 400000u : 1000000u; }
static bool i2c_clock_valid(int speed)
{
    uint32_t hz = clock_get_hz(clk_sys), period = (hz + speed_hz(speed) / 2) / speed_hz(speed);
    return hz && period >= 20 && period <= 65535;
}
int32_t hex_i2c_open(int32_t bus, int32_t address, int32_t speed)
{
    int result = ready();
    HA_USB_NATIVE_POINT(ha_np_hex_i2c_open_ready);
    if (result) return result;
    if (bus < 0 || bus > 1 || address < 8 || address > 0x77 || speed < 0 || speed > 2 ||
        !i2c_clock_valid(speed))
        return HEX_RP_ARGUMENT;
    HexRpI2cPins *pins = &config.i2c[bus];
    Bus *state = &i2c_buses[bus];
    if (state->async_busy) return HEX_RP_BUSY;
    if (pins->sda < 0) return HEX_RP_NOT_CONFIGURED;
    if (duplicate(2, bus, address) || (!state->refs && (roles[pins->sda] || roles[pins->scl])))
        return HEX_RP_BUSY;
    Device *slot = available_slot();
    if (!slot || next_token > INT32_MAX) return HEX_RP_LIMIT;
    if (!state->refs)
    {
        roles[pins->sda] = roles[pins->scl] = I2C_SIGNAL;
        if (!i2c_init(i2c_instance(bus), speed_hz(speed)))
        {
            i2c_deinit(i2c_instance(bus));
            release(pins->sda);
            release(pins->scl);
            return HEX_RP_IO;
        }
        gpio_set_function((uint)pins->sda, GPIO_FUNC_I2C);
        gpio_set_function((uint)pins->scl, GPIO_FUNC_I2C);
        gpio_set_pulls((uint)pins->sda, pins->internal_pullups, false);
        gpio_set_pulls((uint)pins->scl, pins->internal_pullups, false);
        state->initialized = true;
    }
    *slot = (Device){(int32_t)next_token++, 2, bus, address, speed, 0, 0, 0, 0};
    state->refs++;
    return slot->token;
}
int32_t hex_i2c_close(int32_t handle)
{
    int result = ready();
    HA_USB_NATIVE_POINT(ha_np_hex_i2c_close_ready);
    if (result) return result;
    Device *d = find(handle, 2);
    if (!d) return HEX_RP_HANDLE;
    if (i2c_buses[d->bus].async_busy) return HEX_RP_BUSY;
    Bus *state = &i2c_buses[d->bus];
    if (!--state->refs)
    {
        i2c_deinit(i2c_instance(d->bus));
        release(config.i2c[d->bus].sda);
        release(config.i2c[d->bus].scl);
        state->initialized = false;
    }
    d->token = 0;
    return 0;
}
static void i2c_reset(Device *d)
{
    i2c_inst_t *i2c = i2c_instance(d->bus);
    i2c_deinit(i2c);
    i2c_buses[d->bus].initialized = i2c_init(i2c, speed_hz(d->clock)) != 0;
}
int32_t hex_i2c_transfer(int32_t handle, const uint8_t *write, int32_t wo, int32_t wc, uint8_t *read,
                         int32_t ro, int32_t rc, int32_t operation, int32_t *transferred)
{
    if (!transferred) return HEX_RP_ARGUMENT;
    *transferred = 0;
    int result = ready();
    HA_USB_NATIVE_POINT(ha_np_hex_i2c_transfer_ready);
    if (result) return result;
    Device *d = find(handle, 2);
    if (!d) return HEX_RP_HANDLE;
    if (i2c_buses[d->bus].async_busy) return HEX_RP_BUSY;
    uintptr_t tx, rx;
    if (operation < 0 || operation > 2 || !slice(write, wo, wc, 1, &tx) || !slice(read, ro, rc, 1, &rx) ||
        wc > INT32_MAX - rc || (operation == 0 && rc) || (operation == 1 && wc))
        return HEX_RP_ARGUMENT;
    if (!wc && !rc) return 1;
    if (!i2c_clock_valid(d->clock)) return HEX_RP_ARGUMENT;
    if (!i2c_buses[d->bus].initialized)
    {
        i2c_reset(d);
        if (!i2c_buses[d->bus].initialized) return HEX_RP_IO;
    }
    i2c_inst_t *i2c = i2c_instance(d->bus);
    i2c_set_baudrate(i2c, speed_hz(d->clock));
    absolute_time_t deadline = make_timeout_time_us(config.i2c_timeout_us);
    int phases[2] = {wc, rc};
    result = 1;
    for (int phase = 0; phase < 2; phase++)
        if (phases[phase])
        {
            int count = phase == 0 ? i2c_write_blocking_until(i2c, (uint8_t)d->address, (const uint8_t *)tx,
                                                              (size_t)wc, rc != 0, deadline)
                                   : i2c_read_blocking_until(i2c, (uint8_t)d->address, (uint8_t *)rx,
                                                             (size_t)rc, false, deadline);
            if (count == PICO_ERROR_TIMEOUT)
            {
                result = 2;
                break;
            }
            /* SDK groups NACK/no-device and some controller aborts under GENERIC. */
            if (count == PICO_ERROR_GENERIC)
            {
                result = 4;
                break;
            }
            if (count < 0 || count > phases[phase])
            {
                result = 0;
                break;
            }
            *transferred += count;
            if (count != phases[phase])
            {
                result = 3;
                break;
            }
        }
    if (result != 1) i2c_reset(d); /* Clears FIFOs and restart_on_next, including failed nostop. */
    return result;
}

int32_t hex_rp_async_device(int32_t handle, int kind, HexRpAsyncDevice *value)
{
    int result = ready();
    if (result) return result;
    Device *d = find(handle, kind);
    if (!d) return HEX_RP_HANDLE;
    if ((kind == 1 ? spi_buses : i2c_buses)[d->bus].async_busy) return HEX_RP_BUSY;
    *value = (HexRpAsyncDevice){
        d->bus,  d->address, d->clock,         d->mode,
        d->flow, d->active,  d->configuration, kind == 1 ? config.spi_timeout_us : config.i2c_timeout_us};
    return 0;
}
int32_t hex_rp_async_begin(int32_t handle, int kind, int bits)
{
    HexRpAsyncDevice value;
    int result = hex_rp_async_device(handle, kind, &value);
    if (result) return result;
    Device *d = find(handle, kind);
    if (kind == 1)
    {
        if (!clock_valid(d->clock)) return HEX_RP_ARGUMENT;
        if (!spi_buses[d->bus].initialized && !spi_reset(d, bits)) return HEX_RP_IO;
        spi_set_baudrate(spi_instance(d->bus), (uint)d->clock);
        spi_format(d, bits);
    }
    else
    {
        if (!i2c_clock_valid(d->clock)) return HEX_RP_ARGUMENT;
        if (!i2c_buses[d->bus].initialized) i2c_reset(d);
        if (!i2c_buses[d->bus].initialized) return HEX_RP_IO;
        i2c_set_baudrate(i2c_instance(d->bus), speed_hz(d->clock));
    }
    (kind == 1 ? spi_buses : i2c_buses)[d->bus].async_busy = true;
    return 0;
}
void hex_rp_async_end(const HexRpAsyncDevice *value, int kind, int bits, bool reset)
{
    Device temporary = {0,           kind,        value->bus,    value->address,      value->clock,
                        value->mode, value->flow, value->active, value->configuration};
    if (kind == 1)
    {
        if (value->address >= 0) gpio_put((uint)value->address, !value->active);
        if (reset) spi_reset(&temporary, bits);
    }
    else if (reset)
        i2c_reset(&temporary);
    (kind == 1 ? spi_buses : i2c_buses)[value->bus].async_busy = false;
}

/* Minimum-duration wait; allow_thread_yield grants permission, not a scheduler.
 * No managed callback reentry occurs while a synchronous driver is polling. */
int32_t hex_delay_microseconds(int32_t microseconds,int32_t allow_thread_yield)
{
    if (microseconds<0 || allow_thread_yield<0 || allow_thread_yield>1) return -1;
    if (!microseconds) return 0;
    absolute_time_t deadline=make_timeout_time_us((uint64_t)microseconds);
    while (!time_reached(deadline)) tight_loop_contents();
    return 0;
}

int32_t hex_thread_sleep_ms(int32_t milliseconds) {
    if (milliseconds < 0 || !context()) return -1;
    sleep_ms((uint32_t)milliseconds);
    return 0;
}

/* SDK bank callback only publishes POD. No managed execution/allocation in ISR. */
static void gpio_edge(uint pin,uint32_t events) {
    int64_t timestamp=hex_clock_ticks();
    if(events&GPIO_IRQ_EDGE_RISE) hex_irq_push_at(&irq_queue,(int32_t)pin,1,timestamp);
    if(events&GPIO_IRQ_EDGE_FALL) hex_irq_push_at(&irq_queue,(int32_t)pin,2,timestamp);
}
int32_t hex_gpio_irq_configure(int32_t pin,int32_t events) {
    int result=ready(); if(result) return result;
    if(!allowed(pin) || roles[pin]!=GPIO || events<0 || events>3 || (events && modes[pin]>2)) return HEX_RP_ARGUMENT;
    uint32_t saved=save_and_disable_interrupts();
    result=hex_irq_configure(&irq_queue,pin,events);
    if(result<0) { restore_interrupts(saved); return HEX_RP_BUSY; }
    gpio_set_irq_enabled((uint)pin,GPIO_IRQ_EDGE_RISE|GPIO_IRQ_EDGE_FALL,false);
    if(result>0 && events) gpio_set_irq_enabled_with_callback((uint)pin,((events&1)?GPIO_IRQ_EDGE_RISE:0)|((events&2)?GPIO_IRQ_EDGE_FALL:0),true,gpio_edge);
    restore_interrupts(saved); return result;
}
int32_t hex_gpio_irq_poll(int32_t *pin,int32_t *edge,int32_t *generation) {
    int64_t timestamp; return hex_gpio_irq_poll_timed(pin,edge,generation,&timestamp);
}
int32_t hex_gpio_irq_poll_timed(int32_t *pin,int32_t *edge,int32_t *generation,int64_t *timestamp) {
    int result=ready(); if(result) return result;
    if(!pin || !edge || !generation || !timestamp) return HEX_RP_ARGUMENT;
    uint32_t saved=save_and_disable_interrupts(); result=hex_irq_poll_timed(&irq_queue,pin,edge,generation,timestamp); restore_interrupts(saved); return result;
}
int32_t hex_gpio_irq_dropped(void) { int result=ready(); if(result) return result; uint32_t saved=save_and_disable_interrupts(); result=irq_queue.dropped; restore_interrupts(saved); return result; }
int64_t hex_clock_ticks(void) { return (int64_t)(time_us_64()*10u); }
