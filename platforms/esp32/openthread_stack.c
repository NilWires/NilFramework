/* Per-boot ESP-IDF services. Dataset credentials are never generated/logged or
 * erased by this adapter. Must start before the managed callback context. */
#include "nilframework_openthread.h"
#include "sdkconfig.h"
#include "esp_openthread.h"
#include "esp_event.h"
#include "esp_vfs_eventfd.h"
#include "nvs_flash.h"
#if CONFIG_OPENTHREAD_PLATFORM_NETIF
#error NilFramework node profile currently uses native OpenThread UDP without lwIP glue
#endif
static int started,event_owned,eventfd_owned;
int hex_ot_stack_start(void) {
    if(started || event_owned || eventfd_owned)return -3;
    esp_err_t e=nvs_flash_init();if(e)return -8;
    e=esp_event_loop_create_default();
    if(e && e!=ESP_ERR_INVALID_STATE)return -8;
    event_owned=e==ESP_OK;
    esp_vfs_eventfd_config_t events={.max_fds=3};e=esp_vfs_eventfd_register(&events);
    if(e){if(event_owned)esp_event_loop_delete_default();event_owned=0;return -8;}
    eventfd_owned=1;
    static const esp_openthread_config_t config={.platform_config={
        .radio_config={.radio_mode=RADIO_MODE_NATIVE},
        .host_config={.host_connection_mode=HOST_CONNECTION_MODE_NONE},
        .port_config={.storage_partition_name="nvs",.netif_queue_size=10,.task_queue_size=10}
    }};
    e=esp_openthread_start(&config);
    if(e){esp_vfs_eventfd_unregister();if(event_owned)esp_event_loop_delete_default();event_owned=eventfd_owned=0;return -8;}
    started=1;return 0;
}
int hex_ot_stack_stop(void) {
    if(started){if(esp_openthread_stop()!=ESP_OK)return -3;started=0;}
    if(eventfd_owned){if(esp_vfs_eventfd_unregister()!=ESP_OK)return -8;eventfd_owned=0;}
    if(event_owned){if(esp_event_loop_delete_default()!=ESP_OK)return -8;event_owned=0;}
    return 0;
}
