#ifndef NILFRAMEWORK_VOLUMES_H
#define NILFRAMEWORK_VOLUMES_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
/* Optional serialized-owner volume metadata, v1. No implicit mounts/formats.
   enumerate(ordinal) returns 1 + snapshot, 0 at end, or a negative status.
   At most 26 unique upper-case ASCII drive letters, DriveType 1..6 and an
   actual nonnegative total size in bytes. No placeholder capacities.
   BSP serializes mount-table changes with the managed owner (IRQ only queues
   notifications). Enumeration and following refresh calls cannot interleave
   with mount-table mutation. Callback must not retain caller stack pointers.
   filesystem(index) returns UTF-8 length 1..31, 0 at end, or negative status;
   capacity includes NUL. At most eight installed filesystem names. */
typedef struct {int32_t letter,type;int64_t total_bytes;} HexVolumeInfo;
typedef struct {int (*enumerate)(int ordinal,HexVolumeInfo *);int (*filesystem)(int ordinal,char *name,int capacity);} HexVolumeOps;
int hex_volumes_init(uint32_t version,const HexVolumeOps *);
int32_t hex_volume_get(int32_t ordinal,int32_t *letter,int32_t *type,int64_t *total_bytes);
int32_t hex_volume_lookup(int32_t letter,int32_t *type,int64_t *total_bytes);
int32_t hex_volume_filesystem(int32_t ordinal,uint8_t *name,int32_t capacity);
#ifdef __cplusplus
}
#endif
#endif
