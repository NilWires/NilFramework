#include "nilframework_settings.h"
#include <stddef.h>
static uint8_t flash[2][4096], baseline[2][4096];
static int resources, budget = -1, erase_budget = -1, initialized;
static int owner(void *s) {
  (void)s;
  return 1;
}
static int open_store(void *s) {
  (void)s;
  resources++;
  return 0;
}
static void close_store(void *s) {
  (void)s;
  resources--;
}
static int read_store(void *s, int b, int at, uint8_t *out, int n) {
  (void)s;
  if (b < 0 || b > 1 || at < 0 || n < 0 || at > 4096 - n)
    return -2;
  for (int i = 0; i < n; i++)
    out[i] = flash[b][at + i];
  return 0;
}
static int erase_store(void *s, int b) {
  (void)s;
  if (b < 0 || b > 1)
    return -2;
  for (int i = 0; i < 4096; i++) {
    if (erase_budget==0) return -8;
    if (erase_budget>0) erase_budget--;
    flash[b][i] = 255;
  }
  return 0;
}
static int program(void *s, int b, int at, const uint8_t *in, int n) {
  (void)s;
  if (b < 0 || b > 1 || at < 0 || n != 256 || at % 256 || at > 4096 - n)
    return -2;
  for (int i = 0; i < n; i++) {
    if (budget == 0)
      return -8;
    if (budget > 0)
      budget--;
    if ((flash[b][at + i] & in[i]) != in[i])
      return -8;
    flash[b][at + i] = in[i];
  }
  return 0;
}
void model_settings_fail(int n) { budget = n; }
int model_settings_resources(void) { return resources; }
int model_settings_init(void) {
  if (!initialized) {
    for (int i = 0; i < 8192; i++)
      ((uint8_t *)flash)[i] = 255;
    initialized = 1;
  }
  static const HexSettingsOps ops = {owner,      open_store,  close_store,
                                     read_store, erase_store, program};
  HexSettingsConfig c = {1, &ops, flash};
  return hex_settings_init(&c);
}
static int verify(int t, int fresh) {
  uint8_t key[] = {1}, b[256];
  int n = hex_settings_read(t, key, 1, b, 256);
  if (n != 256)
    return 1;
  int val = b[0];
  if (val != 7 && val != 9)
    return 2;
  if (!fresh && val != 7)
    return 3;
  for (int i = 0; i < 256; i++)
    if (b[i] != val)
      return 4;
  uint8_t keep[]={2};if(hex_settings_read(t,keep,1,b,256)!=2||b[0]!=3||b[1]!=4)return 5;
  return 0;
}
static uint32_t header_crc(const uint8_t *p) {
  uint32_t c=UINT32_MAX;
  for(int i=0;i<24;i++){c^=p[i];for(int b=0;b<8;b++)c=(c>>1)^((c&1)?UINT32_C(0xedb88320):0);}
  return ~c;
}
int run_settings_powercuts(void) {
  if (model_settings_init() < 0)
    return 1;
  int t = hex_settings_open();
  if (t < 0)
    return 2;
  uint8_t k[] = {1}, v[256];
  for (int i = 0; i < 256; i++)
    v[i] = 7;
  if (hex_settings_write(t, k, 1, v, 256) < 0 || hex_settings_close(t) < 0)
    return 3;
  {uint8_t keep[]={2},data[]={3,4};t=hex_settings_open();if(t<0||hex_settings_write(t,keep,1,data,2)<0||hex_settings_close(t)<0)return 10;}
  for (int i = 0; i < 8192; i++)
    ((uint8_t *)baseline)[i] = ((uint8_t *)flash)[i];
#ifdef HA_POWER_CUT_EXHAUSTIVE
  for (int cut = 0; cut <= 768; cut++) {
#else
  static const int cuts[] = {0,   1,   31,  32,  255, 256, 257,
                             511, 512, 543, 544, 767, 768};
  for (unsigned q = 0; q < sizeof(cuts) / sizeof(cuts[0]); q++) {
    int cut = cuts[q];
#endif
    for (int i = 0; i < 8192; i++)
      ((uint8_t *)flash)[i] = ((uint8_t *)baseline)[i];
    budget = -1;
    t = hex_settings_open();
    if (t < 0)
      return 4;
    for (int i = 0; i < 256; i++)
      v[i] = 9;
    budget = cut;
    int e = hex_settings_write(t, k, 1, v, 256);
    budget = -1;
    if (e < 0 && e != -8)
      return 5;
    if (hex_settings_close(t) < 0)
      return 6;
    t = hex_settings_open();
    if (t < 0 || verify(t, 1))
      return 7;
    if (hex_settings_close(t) < 0)
      return 8;
  }
  static const int erase_cuts[]={0,1,255,256,2048,4095,4096};
  for(unsigned q=0;q<sizeof(erase_cuts)/sizeof(erase_cuts[0]);q++) {
    for(int i=0;i<8192;i++)((uint8_t*)flash)[i]=((uint8_t*)baseline)[i];
    t=hex_settings_open();if(t<0)return 11;
    erase_budget=erase_cuts[q];int e=hex_settings_write(t,k,1,v,256);erase_budget=-1;
    if(e<0&&e!=-8)return 12;
    if(hex_settings_close(t)<0)return 13;
    t=hex_settings_open();if(t<0||verify(t,1))return 14;
    if(hex_settings_close(t)<0)return 15;
  }
  /* Two CRC-valid but conflicting records with the same generation must not
     be selected arbitrarily. Body snapshots deliberately remain different. */
  for(int i=0;i<8192;i++)((uint8_t*)flash)[i]=((uint8_t*)baseline)[i];
  for(int i=8;i<16;i++)flash[0][i]=flash[1][i];
  uint32_t checksum=header_crc(flash[0]);
  for(int i=0;i<4;i++)flash[0][24+i]=(uint8_t)(checksum>>(8*i));
  if(hex_settings_open()!=-12||resources)return 18;
  /* Corruption must neither auto-format nor acquire a leaked provider. */
  for(int b=0;b<2;b++)for(int i=0;i<4096;i++)flash[b][i]=0;
  if(hex_settings_open()!=-12||resources)return 16;
  for(int b=0;b<2;b++)for(int i=0;i<4096;i++)if(flash[b][i]!=0)return 17;
  /* Restore a valid snapshot for repeated entry execution. */
  for(int i=0;i<8192;i++)((uint8_t*)flash)[i]=((uint8_t*)baseline)[i];
  return resources ? 9 : 0;
}
