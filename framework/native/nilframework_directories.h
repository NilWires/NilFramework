#ifndef NILFRAMEWORK_DIRECTORIES_H
#define NILFRAMEWORK_DIRECTORIES_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
/* Optional filesystem extension, separate from HexFileOps v1 and runtime ABI.
   Serialized owner only. All paths are bounded UTF-8; the BSP resolves mounted
   volumes and rejects escapes/symlinks. No callback retains borrowed buffers.
   open returns a nonzero cursor, including partial acquisition on failure.
   close ALWAYS consumes the cursor, even when it returns an I/O error.
   next returns byte length 1..255, zero at end, or negative error. Entry names
   contain no separators, colon, NUL, '.' or '..'; kind is 0=file, 1=directory.
   create includes parents and succeeds for an existing directory, never a file.
   remove deletes an empty directory only. move must not overwrite an existing
   target and must reject cross-volume moves. Other clients cannot race these
   operations outside the BSP's serialization/ownership contract. */
typedef struct {
 int (*open)(const char *path,uintptr_t *cursor);
 int (*next)(uintptr_t cursor,char *name,int capacity,int *kind);
 int (*close)(uintptr_t cursor);
 int (*create)(const char *path);
 int (*remove)(const char *path);
 int (*move)(const char *source,const char *target,int directory);
} HexDirectoryOps;
int hex_directories_init(uint32_t version,const HexDirectoryOps *ops);
int32_t hex_directory_open(const uint8_t *path,int32_t length);
int32_t hex_directory_next(int32_t token,uint8_t *name,int32_t capacity,int32_t *kind);
int32_t hex_directory_close(int32_t token);
int32_t hex_directory_create(const uint8_t *path,int32_t length);
int32_t hex_directory_remove(const uint8_t *path,int32_t length);
int32_t hex_directory_move(const uint8_t *source,int32_t source_length,const uint8_t *target,int32_t target_length,int32_t directory);
/* After hex_esp32_files_init: reuses those exact mounted roots, no mount/format. */
int hex_esp32_directories_init(void);
#ifdef __cplusplus
}
#endif
#endif
