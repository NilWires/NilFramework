#include <stdint.h>
/* Existing optional USB agent query; a release image without that agent is
   detached. This does not claim to detect an arbitrary external SWD debugger. */
#if defined(__GNUC__) || defined(__clang__)
extern int ha_usb_debug_attached(void) __attribute__((weak));
int32_t hex_debugger_attached(void){if(!ha_usb_debug_attached)return 0;int state=ha_usb_debug_attached();return state==0 || state==1?state:-8;}
#else
int32_t hex_debugger_attached(void){return 0;}
#endif
