namespace nanoFramework.Runtime.Native;
// Platform designates the selected framework family, not a guessed board model.
public static partial class SystemInfo {
 public static string Platform {
  get {
#if NILFRAMEWORK_ESP32
   return "ESP32";
#elif NILFRAMEWORK_STM32
   return "STM32";
#elif NILFRAMEWORK_RP2354
   return "RP2354";
#elif NILFRAMEWORK_NRF54L15
   return "NRF54L15";
#else
#error A single NilFramework platform is required
#endif
  }
 }
}
