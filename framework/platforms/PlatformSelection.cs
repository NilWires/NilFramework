// Exactly one platform is required, including when symbols are supplied manually.
#if (NILFRAMEWORK_NRF54L15 && (NILFRAMEWORK_RP2354 || NILFRAMEWORK_ESP32 || NILFRAMEWORK_STM32)) || (NILFRAMEWORK_RP2354 && NILFRAMEWORK_ESP32) || (NILFRAMEWORK_RP2354 && NILFRAMEWORK_STM32) || (NILFRAMEWORK_ESP32 && NILFRAMEWORK_STM32)
#error Conflicting NilFramework platform symbols
#endif
#if !NILFRAMEWORK_RP2354 && !NILFRAMEWORK_ESP32 && !NILFRAMEWORK_STM32 && !NILFRAMEWORK_NRF54L15
#error Missing NilFramework platform symbol
#endif
#if NILFRAMEWORK_MODEL && !NILFRAMEWORK_MODEL_BACKEND
#error Model symbols must be selected through NilFrameworkBackend=Model
#endif
