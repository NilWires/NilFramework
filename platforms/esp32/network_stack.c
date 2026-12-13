/* Per-boot network services of an ESP32 board: the Wi-Fi station, the TCP/IP stack and the
 * NilFramework providers on top of them (interfaces, DNS, sockets, Wi-Fi), and the system clock.
 *
 * This is the board-support part the provider headers ask for. It starts the radio in
 * station mode without credentials: an application connects through the managed Wi-Fi API.
 * Credentials are kept in RAM only; nothing is written to Flash by this file.
 * No function here calls managed code. */
#include "nilframework_esp32_network.h"
#include "nilframework_esp32_netif.h"
#include "nilframework_esp32_wifi.h"
#include "nilframework_dns.h"
#include "nilframework_sockets.h"
#include "nilframework_system.h"
#include "esp_event.h"
#include "esp_log.h"
#include "esp_netif.h"
#include "esp_wifi.h"
#include "esp_wifi_default.h"
#include "nvs_flash.h"
#include "freertos/FreeRTOS.h"
#include "freertos/queue.h"
#include "freertos/task.h"
#include <stdatomic.h>

typedef struct { void (*job)(void *); void *argument; } Job;

static esp_netif_t *station;
static QueueHandle_t jobs;
static atomic_int reconnect, stage;
/* The link as the driver's events report it, for one connect request: */
static atomic_int associated, established, failure, attempts;

/* Deferred native work of the Wi-Fi provider (a scan blocks for seconds). */
static void worker(void *unused) {
    (void)unused;
    for (;;) {
        Job next;
        if (xQueueReceive(jobs, &next, portMAX_DELAY) == pdTRUE) next.job(next.argument);
    }
}

static esp_err_t dispatch(void (*job)(void *), void *argument) {
    Job next = { job, argument };
    return xQueueSend(jobs, &next, 0) == pdTRUE ? ESP_OK : ESP_ERR_NO_MEM;
}

static esp_err_t set_reconnection(int automatic) {
    atomic_store(&reconnect, automatic != 0);
    /* Switching it off marks the start of a connect or disconnect request: forget the last one. */
    if (!automatic) { atomic_store(&established, 0); atomic_store(&failure, 0); atomic_store(&attempts, 0); }
    return ESP_OK;
}

static int link_state(void) {
    int failed = atomic_load(&failure);
    return failed ? -failed : atomic_load(&associated);
}

static void on_connected(void *unused, esp_event_base_t base, int32_t id, void *data) {
    (void)unused; (void)base; (void)id; (void)data;
    atomic_store(&associated, 1);
    atomic_store(&established, 1);
}

/* A connect request ends with the first answer that will not change by trying again
 * (a wrong password, no such network); other failures are tried three times.
 * The reconnection policy: a link that was established and then lost is restored while
 * the application asked for automatic reconnection. */
static void on_disconnected(void *unused, esp_event_base_t base, int32_t id, void *data) {
    (void)unused; (void)base; (void)id;
    const wifi_event_sta_disconnected_t *event = data;
    atomic_store(&associated, 0);
    if (atomic_load(&established)) {
        if (atomic_load(&reconnect)) (void)esp_wifi_connect();
        return;
    }
    if (atomic_load(&failure)) return;
    int status = 5;
    switch (event ? event->reason : 0) {
        case WIFI_REASON_AUTH_FAIL:
            /* An access point that still remembers the station from before a reset refuses its
             * first authentication at once; the password is not involved yet. Only a refusal
             * that repeats is reported as a credential failure. */
            if (atomic_fetch_add(&attempts, 1) < 2 && esp_wifi_connect() == ESP_OK) return;
            status = 1; break;
        case WIFI_REASON_4WAY_HANDSHAKE_TIMEOUT: case WIFI_REASON_HANDSHAKE_TIMEOUT: case WIFI_REASON_MIC_FAILURE:
            status = 1; break;
        case WIFI_REASON_NO_AP_FOUND:
            status = 2; break;
        case WIFI_REASON_ASSOC_LEAVE:
            return; /* Our own disconnect request. */
        default:
            if (atomic_fetch_add(&attempts, 1) < 2 && esp_wifi_connect() == ESP_OK) return;
    }
    /* The reason is the only evidence when a correct password is refused. */
    ESP_LOGW("nilframework", "Wi-Fi connect failed: reason %d, status %d", event ? (int)event->reason : 0, status);
    atomic_store(&failure, status);
}

int hex_esp32_network_stage(void) { return atomic_load(&stage); }

int hex_esp32_network_start(void) {
    if (atomic_load(&stage) != 0) return -10048;
    /* The Wi-Fi driver keeps its calibration data in NVS. A partition that cannot be opened
     * is reported, never erased here: it may hold the application's settings. */
    esp_err_t e = nvs_flash_init();
    if (e != ESP_OK) return -10050;
    atomic_store(&stage, 1);
    if (esp_netif_init() != ESP_OK) return -10050;
    atomic_store(&stage, 2);
    e = esp_event_loop_create_default();
    if (e != ESP_OK && e != ESP_ERR_INVALID_STATE) return -10050;
    atomic_store(&stage, 3);
    station = esp_netif_create_default_wifi_sta();
    if (!station) return -10055;
    atomic_store(&stage, 4);
    wifi_init_config_t driver = WIFI_INIT_CONFIG_DEFAULT();
    if (esp_wifi_init(&driver) != ESP_OK) return -10050;
    atomic_store(&stage, 5);
    if (esp_wifi_set_storage(WIFI_STORAGE_RAM) != ESP_OK || esp_wifi_set_mode(WIFI_MODE_STA) != ESP_OK) return -10050;
    if (esp_event_handler_instance_register(WIFI_EVENT, WIFI_EVENT_STA_DISCONNECTED, on_disconnected, NULL, NULL) != ESP_OK
        || esp_event_handler_instance_register(WIFI_EVENT, WIFI_EVENT_STA_CONNECTED, on_connected, NULL, NULL) != ESP_OK) return -10050;
    atomic_store(&stage, 6);
    if (esp_wifi_start() != ESP_OK) return -10050;
    atomic_store(&stage, 7);
    jobs = xQueueCreate(4, sizeof(Job));
    if (!jobs || xTaskCreate(worker, "nf_wifi", 4096, NULL, 5, NULL) != pdPASS) return -10055;
    atomic_store(&stage, 8);

    /* Interface type 71 is IEEE 802.11; index 0 is the station. */
    const HexEspNetif interfaces[] = { { station, 71, 0, 1 } };
    int result = hex_esp32_netif_init(interfaces, 1);
    if (result < 0) return result;
    atomic_store(&stage, 9);
    if ((result = hex_esp32_dns_init()) < 0) return result;
    atomic_store(&stage, 10);
    if ((result = hex_esp32_sockets_init()) < 0) return result;
    atomic_store(&stage, 11);
    const HexEspWifiConfig wifi = { station, 0, 20000, 5000, set_reconnection, dispatch, link_state };
    if ((result = hex_esp32_wifi_init(&wifi)) < 0) return result;
    /* The system clock, not set yet: the application or its SNTP client sets it. */
    if ((result = hex_esp32_system_init(0)) < 0) return result;
    atomic_store(&stage, 12);
    return 0;
}
