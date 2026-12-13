/* Replaced at the function boundary by usb_agent_model.py, never by RSP mocks. */
#include "usb_debug.h"
__attribute__((used)) const int ha_model_transport_marker=1;
int ha_usb_read(void) { return -1; }
void ha_usb_write(const char *data,size_t n) { (void)data;(void)n; }
int ha_usb_connected(void) { return 1; }
int ha_usb_can_stop(void) { return 1; }
void ha_usb_idle(void) { }
