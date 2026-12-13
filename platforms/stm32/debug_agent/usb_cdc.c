/* Debug-agent transport over the chip's own USB port. Debug firmware only.
 * The board appears as a standard serial port (CDC ACM), which current
 * desktop systems drive without an added driver. The agent protocol and its
 * safe points are the same as on a UART; this file is the USB device.
 *
 * Full-speed OTG core on PA11/PA12. The system clock stays on the source the
 * board profile selected; only the 48 MHz the core needs is added:
 * - STM32F4: the main PLL fed by the board crystal;
 * - STM32H7: the internal 48 MHz oscillator, trimmed against the start-of-frame
 *   signal of the bus, so no board data is needed. */
#include "nilframework_stm32_hal.h"
#include "usb_debug.h"
#include <string.h>
#if !defined(HEX_AGENT_FLASH_BYTES) || !defined(HEX_AGENT_RAM_BASE) || !defined(HEX_AGENT_RAM_BYTES)
#error The build must provide the Flash size and RAM window the agent may read
#endif
#if defined(NILFRAMEWORK_STM32_F4)
#if !defined(HEX_AGENT_USB_HSE_HZ)
#error The USB debug agent on STM32F4 needs the board crystal frequency
#endif
#if HEX_AGENT_USB_HSE_HZ % 1000000 || HEX_AGENT_USB_HSE_HZ < 4000000 || HEX_AGENT_USB_HSE_HZ > 26000000
#error The crystal must be a whole number of MHz between 4 and 26
#endif
#define AGENT_USB_AF GPIO_AF10_OTG_FS
#define AGENT_USB_CLOCK() __HAL_RCC_USB_OTG_FS_CLK_ENABLE()
#elif defined(NILFRAMEWORK_STM32_H7)
#define AGENT_USB_AF GPIO_AF10_OTG2_FS
#define AGENT_USB_CLOCK() __HAL_RCC_USB2_OTG_FS_CLK_ENABLE()
#else
#error The USB debug agent is implemented for STM32F4 and STM32H7
#endif
enum { PACKET = 64, DATA_OUT = 0x01, DATA_IN = 0x81, NOTIFY_IN = 0x82 };
enum { CONTROL_IDLE, CONTROL_DATA_IN, CONTROL_DATA_OUT, CONTROL_STATUS };
const uint32_t hex_stm32_agent_no_fp[34];
static PCD_HandleTypeDef pcd;
static volatile uint8_t ring[512];
static volatile uint32_t head, tail;
static volatile uint8_t configured, sending, receive_paused, send_failed;
static uint8_t received[PACKET], outgoing[256], reply[PACKET], line_coding[7] = {0x00, 0xc2, 0x01, 0x00, 0, 0, 8};
static const uint8_t *control_data;
static uint32_t control_left;
static uint8_t control_state, control_last_full, control_short;
void hex_stm32_enter_system_loader(void);

static const uint8_t device_descriptor[18] = {
    18, 1, 0x00, 0x02, 2, 0, 0, PACKET,
    0x83, 0x04, 0x40, 0x57, /* 0483:5740, the vendor's virtual serial port identity */
    0x00, 0x02, 1, 2, 3, 1};
static const uint8_t configuration_descriptor[67] = {
    9, 2, 67, 0, 2, 1, 0, 0x80, 50,
    9, 4, 0, 0, 1, 2, 2, 1, 0,
    5, 0x24, 0, 0x10, 0x01,
    5, 0x24, 1, 0, 1,
    4, 0x24, 2, 2,
    5, 0x24, 6, 0, 1,
    7, 5, NOTIFY_IN, 3, 8, 0, 16,
    9, 4, 1, 0, 2, 0x0a, 0, 0, 0,
    7, 5, DATA_OUT, 2, PACKET, 0, 0,
    7, 5, DATA_IN, 2, PACKET, 0, 0};

void OTG_FS_IRQHandler(void) { HAL_PCD_IRQHandler(&pcd); }
void HAL_PCD_MspInit(PCD_HandleTypeDef *handle)
{
    (void)handle;
    __HAL_RCC_GPIOA_CLK_ENABLE();
    GPIO_InitTypeDef pins = {.Pin = GPIO_PIN_11 | GPIO_PIN_12, .Mode = GPIO_MODE_AF_PP, .Pull = GPIO_NOPULL,
                             .Speed = GPIO_SPEED_FREQ_VERY_HIGH, .Alternate = AGENT_USB_AF};
    HAL_GPIO_Init(GPIOA, &pins);
    AGENT_USB_CLOCK();
    HAL_NVIC_SetPriority(OTG_FS_IRQn, 14, 0);
    HAL_NVIC_EnableIRQ(OTG_FS_IRQn);
}
/* `shorter`: the reply is shorter than the host asked for, so one that ends on a
 * full packet needs an empty packet after it. */
static void control_send(const uint8_t *data, uint32_t count, int shorter)
{
    uint32_t part = count > PACKET ? PACKET : count;
    control_state = CONTROL_DATA_IN;
    control_short = (uint8_t)shorter;
    control_data = data + part;
    control_left = count - part;
    control_last_full = part == PACKET;
    HAL_PCD_EP_Transmit(&pcd, 0x00, (uint8_t *)data, part);
}
static void control_status(void)
{
    control_state = CONTROL_STATUS;
    HAL_PCD_EP_Transmit(&pcd, 0x00, NULL, 0);
}
static void control_stall(void)
{
    control_state = CONTROL_IDLE;
    HAL_PCD_EP_SetStall(&pcd, 0x80);
    HAL_PCD_EP_SetStall(&pcd, 0x00);
}
static uint32_t string_descriptor(uint8_t index)
{
    static const char *const text[] = {"NilFramework", "NilFramework STM32 debug port"};
    char serial[13];
    const char *source;
    if (index == 0) { reply[0] = 4; reply[1] = 3; reply[2] = 0x09; reply[3] = 0x04; return 4; }
    if (index == 1 || index == 2) source = text[index - 1];
    else if (index == 3) {
        /* The same 12 digits the system loader reports, so one board keeps one serial number. */
        const uint32_t *id = (const uint32_t *)UID_BASE;
        uint32_t first = id[0] + id[2], second = id[1];
        for (int i = 0; i < 12; i++) {
            uint32_t nibble = i < 8 ? first >> (28 - 4 * i) & 15u : second >> (28 - 4 * (i - 8)) & 15u;
            serial[i] = (char)(nibble < 10 ? '0' + nibble : 'A' + nibble - 10);
        }
        serial[12] = 0;
        source = serial;
    } else return 0;
    uint32_t length = strlen(source);
    if (2 + 2 * length > sizeof(reply)) length = (sizeof(reply) - 2) / 2;
    reply[0] = (uint8_t)(2 + 2 * length);
    reply[1] = 3;
    for (uint32_t i = 0; i < length; i++) { reply[2 + 2 * i] = (uint8_t)source[i]; reply[3 + 2 * i] = 0; }
    return reply[0];
}
void HAL_PCD_ResetCallback(PCD_HandleTypeDef *handle)
{
    configured = 0; sending = 0; receive_paused = 0; control_state = CONTROL_IDLE;
    HAL_PCD_EP_Open(handle, 0x00, PACKET, EP_TYPE_CTRL);
    HAL_PCD_EP_Open(handle, 0x80, PACKET, EP_TYPE_CTRL);
    HAL_PCD_SetAddress(handle, 0);
}
void HAL_PCD_SetupStageCallback(PCD_HandleTypeDef *handle)
{
    const uint8_t *setup = (const uint8_t *)handle->Setup;
    uint8_t type = setup[0], request = setup[1];
    uint16_t value = (uint16_t)(setup[2] | setup[3] << 8), length = (uint16_t)(setup[6] | setup[7] << 8);
    uint32_t count = 0;
    const uint8_t *data = reply;
    control_state = CONTROL_IDLE;
    if ((type & 0x60) == 0x20) {
        /* Serial-port class requests. Line settings are stored and otherwise ignored. */
        if (request == 0x20 && length == sizeof(line_coding)) {
            control_state = CONTROL_DATA_OUT;
            HAL_PCD_EP_Receive(handle, 0x00, line_coding, sizeof(line_coding));
        } else if (request == 0x21) control_send(line_coding, length < sizeof(line_coding) ? length : sizeof(line_coding), 0);
        else if (request == 0x22 && !length) control_status();
        else control_stall();
        return;
    }
    if (type & 0x60) { control_stall(); return; }
    switch (request) {
    case 0: /* GET_STATUS */
        reply[0] = 0; reply[1] = 0; count = 2; break;
    case 1: /* CLEAR_FEATURE: only an endpoint halt exists here */
        if ((type & 0x1f) == 2 && (setup[4] & 0x7f)) HAL_PCD_EP_ClrStall(handle, setup[4]);
        control_status(); return;
    case 5: /* SET_ADDRESS */
        HAL_PCD_SetAddress(handle, (uint8_t)(value & 0x7f));
        control_status(); return;
    case 6: /* GET_DESCRIPTOR */
        if (value >> 8 == 1) { data = device_descriptor; count = sizeof(device_descriptor); }
        else if (value >> 8 == 2) { data = configuration_descriptor; count = sizeof(configuration_descriptor); }
        else if (value >> 8 == 3) count = string_descriptor((uint8_t)value);
        break;
    case 8: /* GET_CONFIGURATION */
        reply[0] = configured; count = 1; break;
    case 9: /* SET_CONFIGURATION */
        if (value > 1) break;
        if (value && !configured) {
            HAL_PCD_EP_Open(handle, DATA_IN, PACKET, EP_TYPE_BULK);
            HAL_PCD_EP_Open(handle, DATA_OUT, PACKET, EP_TYPE_BULK);
            HAL_PCD_EP_Open(handle, NOTIFY_IN, 8, EP_TYPE_INTR);
            head = tail = 0; sending = 0; receive_paused = 0; send_failed = 0;
            HAL_PCD_EP_Receive(handle, DATA_OUT, received, PACKET);
        }
        configured = (uint8_t)value;
        control_status(); return;
    case 10: /* GET_INTERFACE */
        reply[0] = 0; count = 1; break;
    case 11: /* SET_INTERFACE */
        control_status(); return;
    default: break;
    }
    if (!count || !(type & 0x80)) { control_stall(); return; }
    control_send(data, count < length ? count : length, count < length);
}
void HAL_PCD_DataInStageCallback(PCD_HandleTypeDef *handle, uint8_t endpoint)
{
    if (endpoint == (DATA_IN & 0x7f)) { sending = 0; return; }
    if (endpoint) return;
    if (control_state == CONTROL_DATA_IN) {
        if (control_left) {
            uint32_t part = control_left > PACKET ? PACKET : control_left;
            const uint8_t *data = control_data;
            control_data += part; control_left -= part; control_last_full = part == PACKET;
            HAL_PCD_EP_Transmit(handle, 0x00, (uint8_t *)data, part);
        } else if (control_last_full && control_short) {
            control_last_full = 0;
            HAL_PCD_EP_Transmit(handle, 0x00, NULL, 0);
        } else {
            control_state = CONTROL_IDLE;
            HAL_PCD_EP_Receive(handle, 0x00, NULL, 0);
        }
    } else control_state = CONTROL_IDLE;
}
static uint32_t ring_free(void) { return (tail + sizeof(ring) - head - 1u) % sizeof(ring); }
void HAL_PCD_DataOutStageCallback(PCD_HandleTypeDef *handle, uint8_t endpoint)
{
    if (!endpoint) {
        if (control_state == CONTROL_DATA_OUT) control_status();
        return;
    }
    if (endpoint != DATA_OUT) return;
    uint32_t count = HAL_PCD_EP_GetRxCount(handle, DATA_OUT);
    /* Space for a whole packet was checked before the endpoint was armed. */
    for (uint32_t i = 0; i < count && i < PACKET; i++) { ring[head] = received[i]; head = (head + 1u) % sizeof(ring); }
    send_failed = 0;
    if (ring_free() >= PACKET) HAL_PCD_EP_Receive(handle, DATA_OUT, received, PACKET);
    else receive_paused = 1; /* The host waits until the agent has read what is buffered. */
}
static int usb_clock(void)
{
    RCC_OscInitTypeDef clock = {0};
#if defined(NILFRAMEWORK_STM32_F4)
    clock.OscillatorType = RCC_OSCILLATORTYPE_HSE;
    clock.HSEState = RCC_HSE_ON;
    clock.PLL.PLLState = RCC_PLL_ON;
    clock.PLL.PLLSource = RCC_PLLSOURCE_HSE;
    clock.PLL.PLLM = HEX_AGENT_USB_HSE_HZ / 1000000; /* 1 MHz into the PLL */
    clock.PLL.PLLN = 192;
    clock.PLL.PLLP = RCC_PLLP_DIV4;
    clock.PLL.PLLQ = 4; /* 192 MHz / 4 = 48 MHz for USB */
    return HAL_RCC_OscConfig(&clock) == HAL_OK;
#else
    RCC_PeriphCLKInitTypeDef source = {0};
    RCC_CRSInitTypeDef trim = {0};
    clock.OscillatorType = RCC_OSCILLATORTYPE_HSI48;
    clock.HSI48State = RCC_HSI48_ON;
    clock.PLL.PLLState = RCC_PLL_NONE;
    if (HAL_RCC_OscConfig(&clock) != HAL_OK) return 0;
    source.PeriphClockSelection = RCC_PERIPHCLK_USB;
    source.UsbClockSelection = RCC_USBCLKSOURCE_HSI48;
    if (HAL_RCCEx_PeriphCLKConfig(&source) != HAL_OK) return 0;
    /* Trim the oscillator to the 1 kHz start-of-frame signal of this USB core. */
    __HAL_RCC_CRS_CLK_ENABLE();
    trim.Prescaler = RCC_CRS_SYNC_DIV1;
    trim.Source = RCC_CRS_SYNC_SOURCE_USB2;
    trim.Polarity = RCC_CRS_SYNC_POLARITY_RISING;
    trim.ReloadValue = __HAL_RCC_CRS_RELOADVALUE_CALCULATE(48000000, 1000);
    trim.ErrorLimitValue = RCC_CRS_ERRORLIMIT_DEFAULT;
    trim.HSI48CalibrationValue = RCC_CRS_HSI48CALIBRATION_DEFAULT;
    HAL_RCCEx_CRSConfig(&trim);
    /* The USB transceiver supply of this family has its own detector that must be on. */
    HAL_PWREx_EnableUSBVoltageDetector();
    return 1;
#endif
}
void ha_usb_debug_init(void)
{
    if (!usb_clock()) return;
    pcd.Instance = USB_OTG_FS;
    pcd.Init.dev_endpoints = 4;
    pcd.Init.speed = PCD_SPEED_FULL;
    pcd.Init.phy_itface = PCD_PHY_EMBEDDED;
    pcd.Init.ep0_mps = PACKET;
    /* Everything else off: no DMA, no VBUS sensing (the pin is not required), no low-power states. */
    if (HAL_PCD_Init(&pcd) != HAL_OK) { pcd.Instance = NULL; return; }
    HAL_PCDEx_SetRxFiFo(&pcd, 0x80);
    HAL_PCDEx_SetTxFiFo(&pcd, 0, 0x40);
    HAL_PCDEx_SetTxFiFo(&pcd, 1, 0x60);
    HAL_PCDEx_SetTxFiFo(&pcd, 2, 0x10);
    HAL_PCD_Start(&pcd);
}
int ha_usb_read(void)
{
    if (head == tail) return -1;
    uint8_t value = ring[tail];
    tail = (tail + 1u) % sizeof(ring);
    if (receive_paused) {
        uint32_t mask = __get_PRIMASK();
        __disable_irq();
        if (receive_paused && configured && ring_free() >= PACKET) { receive_paused = 0; HAL_PCD_EP_Receive(&pcd, DATA_OUT, received, PACKET); }
        if (!mask) __enable_irq();
    }
    return value;
}
static int can_wait(void) { return !__get_PRIMASK() && !__get_BASEPRI() && !__get_IPSR(); }
void ha_usb_write(const char *data, size_t count)
{
    /* Completion arrives by interrupt, so nothing can be sent from a context that blocks it. */
    while (count && configured && !send_failed && can_wait()) {
        uint32_t part = count > sizeof(outgoing) - 1 ? sizeof(outgoing) - 1 : (uint32_t)count;
        /* End every transfer on a short packet so the host hands the data on at once. */
        if (part % PACKET == 0) part--;
        memcpy(outgoing, data, part);
        sending = 1;
        if (HAL_PCD_EP_Transmit(&pcd, DATA_IN, outgoing, part) != HAL_OK) { sending = 0; return; }
        uint32_t start = HAL_GetTick();
        while (sending && configured) {
            if (HAL_GetTick() - start > 250u) {
                /* Nobody reads the port: drop output until the host sends something again. */
                HAL_PCD_EP_Flush(&pcd, DATA_IN);
                sending = 0; send_failed = 1;
                return;
            }
        }
        data += part; count -= part;
    }
}
int ha_usb_connected(void) { return configured; }
int ha_usb_can_stop(void) { return configured && can_wait(); }
void ha_usb_idle(void) {}
int ha_usb_readable(uint32_t address, uint32_t count)
{
    uint32_t end = address + count;
    if (end < address) return 0;
    return (address >= 0x08000000u && end <= 0x08000000u + HEX_AGENT_FLASH_BYTES) ||
           (address >= HEX_AGENT_RAM_BASE && end <= HEX_AGENT_RAM_BASE + HEX_AGENT_RAM_BYTES);
}
void ha_usb_enter_loader(void)
{
    /* Leave the bus first so the host sees this port go before the loader appears. */
    if (can_wait()) HAL_Delay(20);
    HAL_PCD_DevDisconnect(&pcd);
    if (can_wait()) HAL_Delay(50);
    hex_stm32_enter_system_loader();
}
/* Console text: wrapped by the agent while a debugger is attached. */
void hex_stm32_agent_console(const char *text, int count)
{
    if (count <= 0 || !configured) return;
    if (ha_usb_debug_attached()) { if (ha_usb_can_stop()) ha_usb_debug_console(text, (size_t)count); }
    else ha_usb_write(text, (size_t)count);
}
