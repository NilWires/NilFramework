# Optional ESP-IDF component, deliberately separate from GPIO/SPI/I2C.
idf_component_register(SRCS "../esp32/openthread.c" "../esp32/openthread_stack.c" "../../framework/native/openthread_bridge.c"
    INCLUDE_DIRS "../../framework/native" "../../runtime/include"
    REQUIRES openthread nvs_flash esp_event vfs freertos)
target_compile_definitions(${COMPONENT_LIB} PRIVATE NILFRAMEWORK_ESP32=1)
target_compile_options(${COMPONENT_LIB} PRIVATE -fno-strict-aliasing -Wno-misleading-indentation)
