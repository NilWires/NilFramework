"""Actual IDF Wi-Fi/netif declarations with explicit CPU-model config/RTOS types."""
from pathlib import Path
def prepare(out,idf,wifi,netif,libc,host=False):
 out=Path(out);out.mkdir(parents=True,exist_ok=True)
 (out/'sdkconfig.h').write_text('#define CONFIG_IDF_TARGET_ESP32C6 1\n#define CONFIG_SOC_WIFI_HE_SUPPORT 1\n')
 rtos=out/'freertos';rtos.mkdir(exist_ok=True)
 (rtos/'FreeRTOS.h').write_text('#pragma once\n#include <stdint.h>\n#include <stdbool.h>\ntypedef int BaseType_t;typedef unsigned UBaseType_t;typedef uint32_t TickType_t;typedef void *TaskHandle_t;typedef void *QueueHandle_t;typedef void *SemaphoreHandle_t;\n')
 for file in ['task.h','queue.h','semphr.h']:(rtos/file).write_text('#include "FreeRTOS.h"\n')
 paths=[out,Path(wifi)/'components/esp_wifi/include',Path(wifi)/'components/esp_wifi/include/local',Path(wifi)/'components/esp_event/include',Path(netif)/'components/esp_netif/include',Path(idf)/'components/esp_common/include',Path(idf)/'components/esp_hw_support/include',Path(idf)/'components/esp_timer/include']
 return [*['-I'+str(p) for p in paths],'-isystem',str(libc),*(['-D__STDC__=1'] if host else [])]
