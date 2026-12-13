#include "peer_memory.h"
#define CHECK(x) do {if (!(x)) return __LINE__;} while(0)
int main(void)
{
    PeerMemory p;peer_reset(&p);
    CHECK(peer_request(&p)=='N');CHECK(peer_request(&p)=='I');
    CHECK(peer_request(&p)=='L');CHECK(peer_request(&p)=='1');
    peer_receive(&p,0x20);
    for (int i=0;i<16;i++) peer_receive(&p,(uint8_t)(i*17));
    peer_finish(&p);peer_receive(&p,0x20);peer_finish(&p);
    for (int i=0;i<16;i++) CHECK(peer_request(&p)==(uint8_t)(i*17));
    peer_finish(&p);peer_receive(&p,0);peer_receive(&p,255);peer_finish(&p);
    peer_receive(&p,0);peer_finish(&p);CHECK(peer_request(&p)=='N');
    peer_receive(&p,255);peer_receive(&p,0x53);peer_finish(&p);
    peer_receive(&p,255);peer_finish(&p);
    CHECK(peer_request(&p)==0x53);CHECK(peer_request(&p)=='N');
    return 0;
}
