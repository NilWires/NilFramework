# Add this directory as an ESP-IDF component; no startup/app_main is provided.
# ESP-IDF reads a component's requirements in an early pass that sees neither the project's
# variables nor its configuration, only the environment. The network profile is therefore
# announced both ways: by the project variable and by the environment of the build.
set(nilframework_network OFF)
if(NILFRAMEWORK_NETWORK OR "$ENV{NILFRAMEWORK_NETWORK}" STREQUAL "1")
    set(nilframework_network ON)
endif()
# The TLS profile is announced the same two ways, with the folder of the pinned BearSSL sources.
set(nilframework_tls OFF)
if(NILFRAMEWORK_TLS OR "$ENV{NILFRAMEWORK_TLS}" STREQUAL "1")
    set(nilframework_tls ON)
endif()
if(NILFRAMEWORK_PERIPHERALS_ONLY)
    # Explicit MCU profile. Networking/storage remain separate frozen modules;
    # do not compile them just because an application needs GPIO or UART.
    set(nilframework_network_sources)
    set(nilframework_network_requires)
    if(nilframework_network)
        # Opt-in: the Wi-Fi station, the TCP/IP stack and the socket, DNS and interface
        # providers, and the system clock that SNTP and TLS set and read. network_stack.c
        # starts them; nothing else of the frozen modules is built. The TLS and certificate
        # services are here without an engine, so that code which can use TLS (the HTTP client)
        # links in a project without the TLS profile and is refused when it asks for it.
        list(APPEND nilframework_network_sources "network_stack.c" "wifi.c" "netif.c" "dns.c" "sockets.c"
            "system.c" "../../framework/native/system.c"
            "../../framework/native/tls.c" "../../framework/native/x509.c"
            "../../framework/native/wifi.c" "../../framework/native/netif.c"
            "../../framework/native/dns.c" "../../framework/native/sockets.c")
        list(APPEND nilframework_network_requires esp_wifi esp_netif esp_event lwip nvs_flash esp_system)
    endif()
    set(nilframework_tls_dense)
    if(nilframework_tls)
        # Opt-in on top of the network profile: the portable TLS 1.2 client with the BearSSL
        # engine compiled from its sources, and the entropy service it asks for.
        if(NOT nilframework_network)
            message(FATAL_ERROR "The TLS profile needs the network profile")
        endif()
        file(TO_CMAKE_PATH "$ENV{NILFRAMEWORK_BEARSSL_ROOT}" nilframework_bearssl)
        file(GLOB_RECURSE nilframework_bearssl_sources "${nilframework_bearssl}/src/*.c")
        if(NOT nilframework_bearssl_sources)
            message(FATAL_ERROR "NILFRAMEWORK_BEARSSL_ROOT does not name the BearSSL sources")
        endif()
        set(nilframework_tls_dense "../../framework/native/tls_bearssl.c"
            "../../framework/native/x509_bearssl.c" "../../framework/native/entropy.c")
        list(APPEND nilframework_network_sources "tls_stack.c"
            ${nilframework_tls_dense} ${nilframework_bearssl_sources})
    endif()
    idf_component_register(SRCS "devices.c" "analog.c" "uart.c" "console.c"
        "../../framework/native/analog.c" "../../framework/native/uart.c"
        "../../framework/native/port_devices.c" "../../framework/native/port_async_managed.c"
        "../../framework/native/native_events.c" ${nilframework_network_sources}
        INCLUDE_DIRS "." "../../framework/native" "../../runtime/include"
        REQUIRES esp_hw_support hal esp_driver_gpio esp_driver_spi esp_driver_i2c
                 esp_driver_ledc esp_driver_uart esp_adc esp_timer esp_rom freertos
                 ${nilframework_network_requires})
    if(nilframework_network)
        target_compile_definitions(${COMPONENT_LIB} PUBLIC NILFRAMEWORK_NETWORK=1)
        # The provider adapters keep several statements on one line; the indentation check of the
        # ESP-IDF build reads that as a mistake and stops.
        set_source_files_properties("wifi.c" "netif.c" "dns.c" "sockets.c"
            "../../framework/native/wifi.c" "../../framework/native/netif.c"
            "../../framework/native/dns.c" "../../framework/native/sockets.c"
            "../../framework/native/tls.c" "../../framework/native/x509.c"
            PROPERTIES COMPILE_OPTIONS "-Wno-misleading-indentation")
    endif()
    if(nilframework_tls)
        target_compile_definitions(${COMPONENT_LIB} PUBLIC NILFRAMEWORK_TLS=1)
        target_include_directories(${COMPONENT_LIB} PRIVATE "${nilframework_bearssl}/inc" "${nilframework_bearssl}/src")
        set_source_files_properties(${nilframework_tls_dense} PROPERTIES COMPILE_OPTIONS "-Wno-misleading-indentation")
        # The engine as the portable profile uses it: plain 32-bit C, no entropy or time taken
        # from an operating system. Its warnings are not ours to fix.
        set_source_files_properties(${nilframework_bearssl_sources} PROPERTIES
            COMPILE_OPTIONS "-w;-fno-strict-aliasing"
            COMPILE_DEFINITIONS "BR_64=0;BR_INT128=0;BR_UMUL128=0;BR_i386=0;BR_amd64=0;BR_SSE2=0;BR_AES_X86NI=0;BR_POWER8=0;BR_RDRAND=0;BR_ARMEL_CORTEXM_GCC=0;BR_USE_URANDOM=0;BR_USE_GETENTROPY=0;BR_USE_WIN32_RAND=0;BR_USE_UNIX_TIME=0;BR_USE_WIN32_TIME=0")
    endif()
    target_compile_definitions(${COMPONENT_LIB} PUBLIC NILFRAMEWORK_ESP32=1)
    return()
endif()
set(nilframework_wifi_sources)
set(nilframework_directory_sources "directories.c")
set(nilframework_wifi_dependencies)
if(nilframework_network)
    # Seen by the early requirements pass, which always takes this branch.
    list(APPEND nilframework_wifi_dependencies esp_wifi esp_event)
endif()
if(CONFIG_NILFRAMEWORK_WIFI_SDK_PROVIDER)
    list(APPEND nilframework_wifi_sources "wifi.c")
    list(APPEND nilframework_wifi_dependencies esp_wifi)
endif()
idf_component_register(SRCS ${nilframework_wifi_sources} ${nilframework_directory_sources} "../../framework/native/directories.c" "../../framework/native/pulse.c" "sleep.c" "../../framework/native/onewire.c" "../../framework/native/dac.c" "../../framework/native/wifi.c" "netif.c" "../../framework/native/netif.c" "dns.c" "../../framework/native/dns.c" "sockets.c" "../../framework/native/sockets.c" "files.c" "../../framework/native/files.c" "devices.c" "console.c" "i2c_slave.c" "analog.c" "uart.c" "system.c" "../../framework/native/system.c" "settings.c" "../../framework/native/settings.c" "../../framework/native/fault.c" "../../framework/native/uart.c" "../../framework/native/analog.c" "../../framework/native/port_devices.c" "../../framework/native/port_async_managed.c"
    INCLUDE_DIRS "." "../../framework/native" "../../runtime/include"
    REQUIRES ${nilframework_wifi_dependencies} esp_netif lwip vfs nvs_flash esp_system esp_hw_support hal esp_driver_gpio esp_driver_spi esp_driver_i2c esp_driver_ledc esp_driver_uart esp_adc esp_timer esp_rom freertos)
target_compile_definitions(${COMPONENT_LIB} PUBLIC NILFRAMEWORK_ESP32=1)

# Optional native scalar event queue; BSP installs its task/ISR lock hooks.
target_sources(${COMPONENT_LIB} PRIVATE ../../framework/native/native_events.c)

# Optional logical removable-volume notifications; BSP installs IRQ-safe locks.
target_sources(${COMPONENT_LIB} PRIVATE ../../framework/native/storage_events.c)

target_sources(${COMPONENT_LIB} PRIVATE ../../framework/native/sdcard.c)

target_sources(${COMPONENT_LIB} PRIVATE ../../framework/native/volumes.c)

target_sources(${COMPONENT_LIB} PRIVATE ../../framework/native/x509.c)
target_sources(${COMPONENT_LIB} PRIVATE ../../framework/native/tls.c)

target_sources(${COMPONENT_LIB} PRIVATE ../../framework/native/i2s.c)
target_sources(${COMPONENT_LIB} PRIVATE ../../framework/native/rmt.c)
target_sources(${COMPONENT_LIB} PRIVATE ../../framework/native/debugger.c)

target_sources(${COMPONENT_LIB} PRIVATE ../../framework/native/bitconverter.c)
