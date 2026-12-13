#ifndef NILFRAMEWORK_FILES_H
#define NILFRAMEWORK_FILES_H
#include <stdint.h>
#include <stddef.h>
#ifdef __cplusplus
extern "C" {
#endif
/* Optional, serialized-owner filesystem service, separate from runtime ABI.
   Paths are validated UTF-8, zero-terminated, at most 255 bytes. A BSP provider
   must resolve mount names and reject traversal outside its mounted volumes.
   Close always consumes the provider handle, including an I/O failure.
   Read/write synchronously borrow buffers; no managed pointers may be retained.
   Sizes/positions are bounded to INT32_MAX in service version 1. */
typedef struct {
 int (*open)(const char *,int mode,int access,int share,uintptr_t *);
 int (*close)(uintptr_t);
 int (*read)(uintptr_t,uint8_t *,int);
 int (*write)(uintptr_t,const uint8_t *,int);
 int (*seek)(uintptr_t,int offset,int origin);
 int (*length)(uintptr_t);
 int (*resize)(uintptr_t,int);
 int (*flush)(uintptr_t);
 int (*attributes)(const char *,int set,int value);
 int (*remove)(const char *);
} HexFileOps;
/* Initialization/replacement is refused while any file is open. */
int hex_files_init(uint32_t version,const HexFileOps *ops);
int32_t hex_file_open(const uint8_t *,int32_t,int32_t,int32_t,int32_t);
int32_t hex_file_close(int32_t);
int32_t hex_file_read(int32_t,uint8_t *,int32_t,int32_t);
int32_t hex_file_write(int32_t,const uint8_t *,int32_t,int32_t);
int32_t hex_file_seek(int32_t,int32_t,int32_t);
int32_t hex_file_length(int32_t);
int32_t hex_file_resize(int32_t,int32_t);
int32_t hex_file_flush(int32_t);
int32_t hex_file_attributes(const uint8_t *,int32_t,int32_t,int32_t);
int32_t hex_file_delete(const uint8_t *,int32_t);
/* Explicitly mounted, symlink-free ESP VFS roots. NULL disables a drive. */
int hex_esp32_files_init(const char *drive_d,const char *drive_e,const char *drive_i);
#ifdef __cplusplus
}
#endif
#endif
