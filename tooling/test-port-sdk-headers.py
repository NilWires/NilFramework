"""Syntax-check port sources with actual vendor headers (not a firmware link)."""
import argparse,json,subprocess
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__)
p.add_argument('--esp-libc-include',type=Path,help='Target ESP newlib headers; defaults to --libc-include')
p.add_argument('--esp-target',choices=['esp32','esp32c3','esp32c6'],default='esp32')
for name in ('output','llvm-bin','esp-idf','stm32-hal','cmsis-core','cmsis-device','libc-include'):p.add_argument('--'+name,type=Path,required=True)
a=p.parse_args();repo=Path(__file__).resolve().parents[1];out=a.output.resolve();assert not out.is_relative_to(repo);out.mkdir(parents=True,exist_ok=True)
(out/'stm32f4xx_hal_conf.h').write_bytes((a.stm32_hal/'Inc/stm32f4xx_hal_conf_template.h').read_bytes())
clang=a.llvm_bin/'clang.exe'
def run(name,args):
 for source in ['devices','analog','uart','system','settings']+(['i2c_slave','files'] if name=='esp32' else []):
  r=subprocess.run(list(map(str,[clang,*args,'-fsyntax-only','-ffreestanding','-Werror',repo/f'platforms/{name}/{source}.c'])),capture_output=True,text=True)
  (out/(name+'-'+source+'.log')).write_text(r.stdout+r.stderr,encoding='utf-8');assert r.returncode==0,r.stderr[-5000:];print('PASS real headers',name,source)
run('stm32',['--target=arm-none-eabi','-mcpu=cortex-m4','-mthumb','-DSTM32F407xx','-DNILFRAMEWORK_STM32=1',*sum((['-I',str(p)] for p in (out,a.stm32_hal/'Inc',a.cmsis_core/'CMSIS/Core/Include',a.cmsis_device/'Include',repo/'framework/native')),[])])
# Minimal generated build/libc/RTOS type configuration, deliberately no driver prototypes.
(out/'sdkconfig.h').write_text('#define CONFIG_IDF_TARGET_'+a.esp_target.upper()+' 1\n#define CONFIG_IDF_TARGET "'+a.esp_target+'"\n#define CONFIG_FREERTOS_HZ 1000\n#define CONFIG_I2C_ENABLE_SLAVE_DRIVER_VERSION_2 1\n',encoding='utf-8')
(out/'stdio.h').write_text('typedef struct FILE FILE;\n',encoding='utf-8')
(out/'assert.h').write_text('#define assert(x) ((void)0)\n#define static_assert _Static_assert\n',encoding='utf-8')
(out/'freertos').mkdir(exist_ok=True)
(out/'freertos/FreeRTOS.h').write_text('#pragma once\n#include <stdint.h>\ntypedef uint32_t TickType_t;\ntypedef int BaseType_t;\ntypedef unsigned UBaseType_t;\ntypedef void *TaskHandle_t;\n',encoding='utf-8')
(out/'freertos/FreeRTOS.h').write_text((out/'freertos/FreeRTOS.h').read_text()+"typedef int portMUX_TYPE;\n#define portMUX_INITIALIZER_UNLOCKED 0\n#define portENTER_CRITICAL(p) ((void)(p))\n#define portEXIT_CRITICAL(p) ((void)(p))\n#define portENTER_CRITICAL_ISR(p) ((void)(p))\n#define portEXIT_CRITICAL_ISR(p) ((void)(p))\n#define pdPASS 1\n#define tskIDLE_PRIORITY 0\n#define taskYIELD() ((void)0)\n#define configTICK_RATE_HZ 1000\n",encoding='utf-8')
(out/'freertos/queue.h').write_text('#pragma once\n#include "FreeRTOS.h"\ntypedef void *QueueHandle_t;\nBaseType_t xQueueReceive(QueueHandle_t,void*,TickType_t);\n',encoding='utf-8')
(out/'freertos/task.h').write_text('#include "FreeRTOS.h"\nBaseType_t xTaskCreate(void(*)(void*),const char*,uint32_t,void*,UBaseType_t,void*);\nvoid vTaskDelete(void*);\nvoid vTaskDelay(TickType_t);\nUBaseType_t uxTaskPriorityGet(void*);\nTaskHandle_t xTaskGetCurrentTaskHandle(void);\nBaseType_t xPortInIsrContext(void);\n',encoding='utf-8')
components=a.esp_idf/'components'
includes=[out,a.esp_libc_include or a.libc_include,repo/'framework/native',components/('soc/'+a.esp_target+'/include'),components/('esp_rom/'+a.esp_target+'/include'),components/('hal/'+a.esp_target+'/include'),components/('esp_adc/'+a.esp_target+'/include')]
includes += [components/('soc/'+a.esp_target+'/register')]
includes += [components/'hal/platform_port/include']
includes += sorted(p for p in components.glob('*/include') if p.is_dir())
header_target='riscv32-none-elf' if a.esp_target in ['esp32c3','esp32c6'] else 'i686-pc-windows-msvc'
run('esp32',['--target='+header_target,'-DNILFRAMEWORK_ESP32=1',*sum((['-I',str(p)] for p in includes),[])])
def commit(p):return subprocess.check_output(['git','-C',str(p),'rev-parse','HEAD'],text=True).strip()
(out/'report.json').write_text(json.dumps({'hardwareValidated':False,'firmwareLinked':False,'realVendorHeaders':True,'sources':['devices.c','analog.c','uart.c','system.c','settings.c'],'espSources':['devices.c','analog.c','uart.c','system.c','settings.c','i2c_slave.c','files.c'],'espLibcInclude':str(a.esp_libc_include or a.libc_include),'espHeaderTarget':header_target,'sdkSlaveVersion':2,'espTarget':a.esp_target,'dependencies':{str(p):commit(p) for p in (a.esp_idf,a.stm32_hal,a.cmsis_core,a.cmsis_device)}},indent=2)+'\n',encoding='utf-8')
