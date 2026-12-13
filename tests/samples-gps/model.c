#define i2c_write_blocking_until baseline_i2c_write_blocking_until
#define i2c_read_blocking_until baseline_i2c_read_blocking_until
#include "../pico_devices/adapter_tests.c"
#undef i2c_write_blocking_until
#undef i2c_read_blocking_until
static int mode, position, token, gps_writes, gps_reads;
void model_gps_mode(int value) { mode = value; }
int32_t model_real_i2c_open(int32_t bus, int32_t address, int32_t speed);
int32_t hex_i2c_open(int32_t bus, int32_t address, int32_t speed) {
  token = model_real_i2c_open(bus, address, speed);
  return token;
}
int i2c_write_blocking_until(i2c_inst_t *i2c, uint8_t address,
                             const uint8_t *data, size_t len, bool nostop,
                             absolute_time_t deadline) {
  if (address != 0x68 || len != 1 || nostop || data[0] > 64)
    fault = 20;
  position = data[0];
  gps_writes++;
  return baseline_i2c_write_blocking_until(i2c, address, data, len, nostop,
                                           deadline);
}
int i2c_read_blocking_until(i2c_inst_t *i2c, uint8_t address, uint8_t *data,
                            size_t len, bool nostop, absolute_time_t deadline) {
  static const uint8_t registers[65] = {
      [0] = 1,  [1] = 2,  [2] = 3,     [3] = 4,  [4] = 5,    [5] = 6,  [6] = 2,
      [7] = 9,  [8] = 0,  [9] = 2,     [10] = 2, [11] = 0,   [12] = 2, [13] = 4,
      [14] = 5, [15] = 2, [16] = 3,    [17] = 0, [22] = 'N', [24] = 2, [25] = 1,
      [26] = 1, [27] = 5, [32] = 'W',  [44] = 1, [45] = 2,   [46] = 3, [47] = 5,
      [54] = 5, [55] = 5, [63] = 0x85, [64] = 7};
  if (address != 0x68 || len != 1 || nostop || position > 64)
    fault = 21;
  gps_reads++;
  uint8_t before = data[0];
  int result = baseline_i2c_read_blocking_until(i2c, address, data, len, nostop,
                                                deadline);
  if (mode == 3) {
    data[0] = before;
    return PICO_ERROR_GENERIC;
  }
  if (result == 1) {
    data[0] = registers[position];
    if (mode == 4 && position == 0)
      data[0] = 2;
    if (mode == 4 && position == 1)
      data[0] = 4;
    if (mode == 5 && position == 22)
      data[0] = 'S';
    if (mode == 5 && position == 32)
      data[0] = 'E';
    if (mode == 1 && position == 9)
      data[0] = 0;
    if (mode == 2 && position == 6)
      data[0] = 3;
    if (mode == 2 && position == 7)
      data[0] = 2;
  }
  return result;
}
static HaContext context;
alignas(max_align_t) static unsigned char arena[65536];
extern int32_t ha_entry(HaContext *);
void abort(void) { __builtin_trap(); }
int run_gps(void) {
  device_simulator_reset();
  mode = position = gps_writes = gps_reads = 0;
  token = -1;
  if (ha_context_init(&context, arena, sizeof(arena)) != HA_OK)
    return 1;
  context.stress_gc = 1;
  int result = ha_entry(&context);
  if (result != 255 || context.pending_exception || fault)
    return result + 1000;
  if (!gps_reads || gps_writes != gps_reads || token < 1)
    return 2;
  mode = 3;
  uint8_t sample = 0;
  int32_t transferred = -1;
  if (hex_i2c_transfer(token, NULL, 0, 0, &sample, 0, 1, 1, &transferred) !=
          4 ||
      transferred != 0 || sample != 0)
    return 5;
  /* Upstream driver has no Dispose: demonstrate its live resource, then
   * explicit fixture teardown. */
  if (hex_rp2354_devices_deinit() != HEX_RP_BUSY || hex_i2c_close(token) != 0 ||
      hex_rp2354_devices_deinit() != 0)
    return 3;
  context.statics = NULL;
  HaHeapStats stats;
  return !context.roots && !context.value_roots && !context.handles &&
                 ha_collect(&context) == HA_OK &&
                 ha_heap_stats(&context, &stats) == HA_OK &&
                 stats.objects == stats.literal_objects
             ? 0
             : 4;
}
