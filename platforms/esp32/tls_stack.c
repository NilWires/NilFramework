/* Board support for the TLS profile of an ESP32 application: the services the portable TLS
 * client asks for. It installs the entropy provider, the TLS engine and the certificate decoder.
 * The system clock comes with the network profile. Nothing here sets the time: certificates are
 * checked against the clock, so the application sets it before the first handshake, itself or
 * with its SNTP client. */
#include "nilframework_esp32_network.h"
#include "nilframework_entropy.h"
#include "nilframework_tls.h"
#include "nilframework_x509.h"
#include "esp_random.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"

static TaskHandle_t owner;

static int owned(void *unused) {
    (void)unused;
    return !xPortInIsrContext() && xTaskGetCurrentTaskHandle() == owner;
}

/* The hardware generator gives true random numbers while the radio is on, and the network
 * profile switches it on before this provider is installed. */
static int fill(void *unused, uint32_t words[4]) {
    (void)unused;
    esp_fill_random(words, 4 * sizeof(uint32_t));
    return 0;
}

int hex_esp32_tls_start(void) {
    if (owner) return -10048;
    if (hex_esp32_network_stage() != 12) return -10050;
    owner = xTaskGetCurrentTaskHandle();
    const HexEntropyConfig entropy = { 1, owned, fill, NULL };
    int e = hex_entropy_init(&entropy);
    if (e < 0) return e;
    if ((e = hex_tls_bearssl_init()) < 0) return e;
    return hex_x509_bearssl_init();
}
