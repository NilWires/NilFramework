#ifndef NILFRAMEWORK_NETIF_H
#define NILFRAMEWORK_NETIF_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
enum { HEX_NETIF_UP=1,HEX_NETIF_DHCP=2,HEX_NETIF_AUTO_DNS=4 };
typedef struct {int32_t type;uint32_t flags,config_id;uint8_t mac[6],address[4],mask[4],gateway[4],dns[2][4];int dns_count;} HexNetifInfo;
/* Stable boot-lifetime indices; initialization is one-shot. No native pointer
   reaches managed code. configure may be NULL for a read-only provider. */
typedef struct {int (*count)(void);int (*read)(int index,HexNetifInfo *);int (*configure)(int index,int operation,const uint8_t *data,int count);} HexNetifOps;
int hex_netif_init(uint32_t version,const HexNetifOps *);
int32_t hex_netif_count(void);
/* 44 bytes: LE type/flags/config, MAC at 12, IPv4/mask/gateway at 20/24/28,
   two DNS addresses at 32/36 and LE DNS count at 40. */
int32_t hex_netif_read(int32_t index,uint8_t *record);
int32_t hex_netif_configure(int32_t index,int32_t operation,const uint8_t *data,int32_t count);
#ifdef __cplusplus
}
#endif
#endif
