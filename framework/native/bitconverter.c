#include <stdint.h>
_Static_assert(sizeof(float)==4 && sizeof(double)==8,"The compact profile requires IEEE binary32/binary64 storage");
/* Object representations are copied through unsigned char: no aliasing,
   unaligned accesses, numeric conversion, allocator or runtime state. */
int64_t hex_bitconverter_double_bits(double value){int64_t result;const unsigned char *from=(const unsigned char *)&value;unsigned char *to=(unsigned char *)&result;for(unsigned i=0;i<8;i++)to[i]=from[i];return result;}
double hex_bitconverter_double_from_bits(int64_t value){double result;const unsigned char *from=(const unsigned char *)&value;unsigned char *to=(unsigned char *)&result;for(unsigned i=0;i<8;i++)to[i]=from[i];return result;}
int32_t hex_bitconverter_single_bits(float value){int32_t result;const unsigned char *from=(const unsigned char *)&value;unsigned char *to=(unsigned char *)&result;for(unsigned i=0;i<4;i++)to[i]=from[i];return result;}
float hex_bitconverter_single_from_bits(int32_t value){float result;const unsigned char *from=(const unsigned char *)&value;unsigned char *to=(unsigned char *)&result;for(unsigned i=0;i<4;i++)to[i]=from[i];return result;}
