#ifndef NILFRAMEWORK_MODEL_ESP_CLK_TREE_H
#define NILFRAMEWORK_MODEL_ESP_CLK_TREE_H
#include "sdk_model.h"
typedef int soc_module_clk_t;
#define SPI_CLK_SRC_DEFAULT 1
#define ESP_CLK_TREE_SRC_FREQ_PRECISION_CACHED 0
int esp_clk_tree_src_get_freq_hz(int source,int precision,uint32_t *hz);
#endif
