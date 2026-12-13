add_library(nilframework_rp2354_devices STATIC devices.c async.c analog.c uart.c system.c ../../../framework/native/system.c settings.c ../../../framework/native/settings.c ../../../framework/native/fault.c ../../../framework/native/uart.c ../../../framework/native/analog.c)
target_include_directories(nilframework_rp2354_devices PUBLIC include "${CMAKE_CURRENT_LIST_DIR}/../../../framework/native")
target_link_libraries(nilframework_rp2354_devices PUBLIC hardware_gpio hardware_spi hardware_i2c hardware_dma hardware_adc hardware_pwm hardware_uart hardware_irq hardware_powman hardware_watchdog hardware_flash pico_flash hardware_clocks pico_time)
target_compile_features(nilframework_rp2354_devices PUBLIC c_std_11)
target_compile_options(nilframework_rp2354_devices PRIVATE -Wall -Wextra -Werror)

# Opt-in bridge. Consumers supply/link the portable NilFramework runtime.
add_library(nilframework_rp2354_async_managed STATIC EXCLUDE_FROM_ALL async_managed.c)
target_include_directories(nilframework_rp2354_async_managed PUBLIC "${CMAKE_CURRENT_LIST_DIR}/../../../runtime/include")
target_link_libraries(nilframework_rp2354_async_managed PUBLIC nilframework_rp2354_devices)
target_compile_options(nilframework_rp2354_async_managed PRIVATE -Wall -Wextra -Werror)

add_library(nilframework_rp2354_callbacks STATIC EXCLUDE_FROM_ALL callbacks.c)
target_include_directories(nilframework_rp2354_callbacks PUBLIC include "${CMAKE_CURRENT_LIST_DIR}/../../../runtime/include")
target_link_libraries(nilframework_rp2354_callbacks PUBLIC nilframework_runtime pico_platform_headers)
target_compile_options(nilframework_rp2354_callbacks PRIVATE -Wall -Wextra -Werror)

# Optional native scalar event queue; BSP installs its task/ISR lock hooks.
target_sources(nilframework_rp2354_devices PRIVATE ../../../framework/native/native_events.c)

# Optional socket service; no network backend is installed implicitly.
target_sources(nilframework_rp2354_devices PRIVATE ../../../framework/native/sockets.c)

# Optional bounded DNS service; BSP must provide a resolver.
target_sources(nilframework_rp2354_devices PRIVATE ../../../framework/native/dns.c)

# Optional stable-index network interfaces; BSP must install a provider.
target_sources(nilframework_rp2354_devices PRIVATE ../../../framework/native/netif.c)

# Optional BSP Wi-Fi service.
target_sources(nilframework_rp2354_devices PRIVATE ../../../framework/native/wifi.c)

# Optional DAC service; no physical DAC is assumed.
target_sources(nilframework_rp2354_devices PRIVATE ../../../framework/native/dac.c)
target_sources(nilframework_rp2354_devices PRIVATE ../../../framework/native/onewire.c)
target_sources(nilframework_rp2354_devices PRIVATE ../../../framework/native/pulse.c)
target_sources(nilframework_rp2354_devices PRIVATE ../../../framework/native/directories.c)

# Optional logical removable-volume notifications; BSP installs IRQ-safe locks.
target_sources(nilframework_rp2354_devices PRIVATE ../../../framework/native/storage_events.c)

target_sources(nilframework_rp2354_devices PRIVATE ../../../framework/native/sdcard.c)

target_sources(nilframework_rp2354_devices PRIVATE ../../../framework/native/volumes.c)

target_sources(nilframework_rp2354_devices PRIVATE ../../../framework/native/x509.c)
target_sources(nilframework_rp2354_devices PRIVATE ../../../framework/native/tls.c)

target_sources(nilframework_rp2354_devices PRIVATE ../../../framework/native/i2s.c)
target_sources(nilframework_rp2354_devices PRIVATE ../../../framework/native/debugger.c)

target_sources(nilframework_rp2354_devices PRIVATE ../../../framework/native/bitconverter.c)
