#ifndef NILFRAMEWORK_ESP32_VFS_INTERNAL_H
#define NILFRAMEWORK_ESP32_VFS_INTERNAL_H
/* Shared by the two adapters, not a managed/runtime ABI. Serialized owner.
   Resolves the existing explicitly mounted ASCII, symlink-free VFS roots.
   Cursor reservations prevent remounting while a directory is open. */
#define HX_ESP_VFS_PATH 384
int hex_esp32_vfs_path(const char *logical,char output[HX_ESP_VFS_PATH],int *root_length);
int hex_esp32_vfs_busy(const char *resolved,int subtree);
int hex_esp32_vfs_cursor_change(int delta);
#endif
