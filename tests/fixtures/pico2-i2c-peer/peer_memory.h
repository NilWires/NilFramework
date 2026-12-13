/* Register-memory protocol for a physical I2C qualification peer, not a sensor. */
#ifndef NIL_I2C_PEER_MEMORY_H
#define NIL_I2C_PEER_MEMORY_H
#include <stdbool.h>
#include <stdint.h>

typedef struct {
    uint8_t bytes[256];
    uint8_t address;
    bool expect_address;
} PeerMemory;

static inline void peer_reset(PeerMemory *p)
{
    for (unsigned i=0;i<256;i++) p->bytes[i]=0;
    p->bytes[0]='N';p->bytes[1]='I';p->bytes[2]='L';p->bytes[3]='1';
    p->address=0;p->expect_address=true;
}
static inline void peer_receive(PeerMemory *p,uint8_t value)
{
    if (p->expect_address) {p->address=value;p->expect_address=false;}
    else {if (p->address>=0x20) p->bytes[p->address]=value;p->address++;}
}
static inline uint8_t peer_request(PeerMemory *p) {return p->bytes[p->address++];}
static inline void peer_finish(PeerMemory *p) {p->expect_address=true;}
#endif
