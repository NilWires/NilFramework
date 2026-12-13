#pragma once
#include <stdbool.h>
bool esp_openthread_lock_acquire(unsigned ticks);
void esp_openthread_lock_release(void);
