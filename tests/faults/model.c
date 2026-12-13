#include "../../framework/native/fault.c"
int64_t hex_clock_ticks(void){return INT64_C(1234567890123);}
void model_fault_native(void){hex_fault_note(HEX_FAULT_NATIVE,(int32_t)UINT32_C(0xdeadbeef),UINT32_C(0x10001235),UINT32_C(0x20080000),INT64_C(1234567890123));}
void model_fault_corrupt(int word){if(word>=0&&word<10)retained[word]^=1;}
