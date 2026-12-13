# Include from a board's STM32Cube project. Its HAL target carries CMSIS,
# family configuration, clocks/MSP/IRQ forwarding and calibrated delay hook.
if(NOT TARGET nilframework_stm32_hal)
    message(FATAL_ERROR "Provide nilframework_stm32_hal interface target with matched STM32Cube HAL/CMSIS includes/libraries")
endif()
set(NILFRAMEWORK_STM32_FAMILY "F4" CACHE STRING "STM32 HAL family: F4, G0, G4 or H7")
set_property(CACHE NILFRAMEWORK_STM32_FAMILY PROPERTY STRINGS F4 G0 G4 H7)
if(NOT NILFRAMEWORK_STM32_FAMILY MATCHES "^(F4|G0|G4|H7)$")
    message(FATAL_ERROR "Unsupported NILFRAMEWORK_STM32_FAMILY")
endif()
add_library(nilframework_stm32_devices STATIC devices.c analog.c uart.c system.c ../../framework/native/system.c settings.c ../../framework/native/settings.c ../../framework/native/fault.c ../../framework/native/uart.c ../../framework/native/analog.c ../../framework/native/port_devices.c ../../framework/native/port_async_managed.c)
target_include_directories(nilframework_stm32_devices PUBLIC . ../../framework/native ../../runtime/include)
target_compile_definitions(nilframework_stm32_devices PUBLIC NILFRAMEWORK_STM32=1)
if(NILFRAMEWORK_BOARD_BUS_MAP)
    target_compile_definitions(nilframework_stm32_devices PUBLIC NILFRAMEWORK_BOARD_BUS_MAP=1)
endif()
if(NOT NILFRAMEWORK_STM32_FAMILY STREQUAL "F4")
    target_compile_definitions(nilframework_stm32_devices PUBLIC NILFRAMEWORK_STM32_${NILFRAMEWORK_STM32_FAMILY}=1)
endif()
target_link_libraries(nilframework_stm32_devices PUBLIC nilframework_stm32_hal)

# Optional native scalar event queue; BSP installs its task/ISR lock hooks.
target_sources(nilframework_stm32_devices PRIVATE ../../framework/native/native_events.c)

# Optional socket service; no network backend is installed implicitly.
target_sources(nilframework_stm32_devices PRIVATE ../../framework/native/sockets.c)

# Optional bounded DNS service; BSP must provide a resolver.
target_sources(nilframework_stm32_devices PRIVATE ../../framework/native/dns.c)

# Optional stable-index network interfaces; BSP must install a provider.
target_sources(nilframework_stm32_devices PRIVATE ../../framework/native/netif.c)

# Optional BSP Wi-Fi service.
target_sources(nilframework_stm32_devices PRIVATE ../../framework/native/wifi.c)

# Optional DAC service; no physical DAC is assumed.
target_sources(nilframework_stm32_devices PRIVATE ../../framework/native/dac.c)
target_sources(nilframework_stm32_devices PRIVATE ../../framework/native/onewire.c)
target_sources(nilframework_stm32_devices PRIVATE ../../framework/native/pulse.c)
target_sources(nilframework_stm32_devices PRIVATE ../../framework/native/directories.c)
target_sources(nilframework_stm32_devices PRIVATE utilities.c)
target_sources(nilframework_stm32_devices PRIVATE rtc.c)

option(NILFRAMEWORK_STM32_DAC "Build the explicit DAC1 external-output HAL adapter" OFF)
if(NILFRAMEWORK_STM32_DAC)
    target_sources(nilframework_stm32_devices PRIVATE dac.c)
endif()

# Optional logical removable-volume notifications; BSP installs IRQ-safe locks.
target_sources(nilframework_stm32_devices PRIVATE ../../framework/native/storage_events.c)

target_sources(nilframework_stm32_devices PRIVATE ../../framework/native/sdcard.c)

target_sources(nilframework_stm32_devices PRIVATE ../../framework/native/volumes.c)

target_sources(nilframework_stm32_devices PRIVATE ../../framework/native/x509.c)
target_sources(nilframework_stm32_devices PRIVATE ../../framework/native/tls.c)

target_sources(nilframework_stm32_devices PRIVATE ../../framework/native/i2s.c)
target_sources(nilframework_stm32_devices PRIVATE ../../framework/native/debugger.c)

target_sources(nilframework_stm32_devices PRIVATE ../../framework/native/bitconverter.c)
