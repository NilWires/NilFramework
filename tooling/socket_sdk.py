"""Actual ESP-IDF wrapper/fork socket headers with an explicit CPU-model config.

No socket/driver declarations are manufactured here. RTOS types are sufficient
for the vendor declarations; this is not an IDF firmware configuration or link.
"""
from pathlib import Path

def prepare(out,lwip,idf_port,libc,ipv4=True,ipv6=True,host=False,multicast=True,poll=True):
 out=Path(out);out.mkdir(parents=True,exist_ok=True)
 (out/'sdkconfig.h').write_text('#define CONFIG_IDF_TARGET_ESP32C6 1\n#define CONFIG_FREERTOS_HZ 1000\n#define CONFIG_LWIP_MAX_SOCKETS 8\n')
 (out/'lwipopts.h').write_text('''#define NO_SYS 0
#define LWIP_SOCKET 1
#define MEMP_NUM_NETCONN 32
#define LWIP_NETCONN 1
#define LWIP_TCP 1
#define LWIP_UDP 1
#define LWIP_DNS 1
#define LWIP_SO_RCVTIMEO 1
#define LWIP_SO_SNDTIMEO 1
#define LWIP_COMPAT_SOCKETS 0
#define LWIP_TIMEVAL_PRIVATE 0
#define LWIP_ERRNO_INCLUDE "errno.h"
'''+f'#define LWIP_SOCKET_SELECT {int(poll)}\n#define LWIP_IPV4 {int(ipv4)}\n#define LWIP_IPV6 {int(ipv6)}\n#define LWIP_IGMP {int(ipv4 and multicast)}\n#define LWIP_IPV6_MLD {int(ipv6 and multicast)}\n')
 rtos=out/'freertos';rtos.mkdir(exist_ok=True)
 (rtos/'FreeRTOS.h').write_text('#pragma once\n#include <stdint.h>\n#include <stdbool.h>\ntypedef void *TaskHandle_t;typedef void *QueueHandle_t;typedef void *SemaphoreHandle_t;typedef uint32_t TickType_t;\n/* ESP-IDF v6 keeps the storage of its semaphores and queues inside the port\'s types. */\ntypedef struct {void *storage[24];} StaticQueue_t;typedef StaticQueue_t StaticSemaphore_t;\n')
 for file in ['task.h','queue.h','semphr.h']:(rtos/file).write_text('#include "FreeRTOS.h"\n')
 port=Path(idf_port)/'components/lwip'
 return ['-I'+str(out),'-I'+str(port/'include'),'-I'+str(Path(lwip)/'src/include'),'-I'+str(port/'port/esp32xx/include'),'-I'+str(port/'port/freertos/include'),'-isystem',str(libc),*(['-D__STDC__=1','-DSSIZE_MAX=__INTPTR_MAX__'] if host else [])]
