#include "nilframework_nrf54.h"
#include <string.h>
#include <zephyr/kernel.h>
/* Dedicated native worker: no managed context, pointer or delegate crosses
 * the thread boundary. Cancellation waits for bounded SDK I/O to quiesce. */
typedef struct {
  struct k_work work;
  int used, kind, address, wc, rc, op, bits, result, count;
  volatile int done, cancel;
  const HxPortConfig *config;
  void *device;
  uint8_t tx[512], rx[512];
} Operation;
static Operation slots[4];
static struct k_work_q queue;
K_THREAD_STACK_DEFINE(worker_stack, 4096);
static int started;
static void execute(struct k_work *work) {
  Operation *s = CONTAINER_OF(work, Operation, work);
  if (s->cancel) {
    s->result = -10;
    s->count = 0;
  } else if (s->kind)
    s->result = hx_i2c_transfer(s->config, s->device, s->address, s->tx, s->wc,
                                s->rx, s->rc, s->op, &s->count);
  else {
    s->result = hx_spi_transfer(s->config, s->device, s->tx, s->rx,
                                s->wc ? s->wc : s->rc, s->op, s->bits);
    s->count = s->wc ? s->wc : s->rc;
  }
  uintptr_t lock = hx_irq_lock(0);
  s->done = 1;
  hx_irq_unlock(lock, 0);
}
int hx_async_start(const HxPortConfig *config, void *device, int kind,
                   int address, const void *w, int wc, void *r, int rc, int op,
                   int bits, void **out) {
  (void)r;
  if (bits != 8 || wc < 0 || rc < 0 || wc > 512 || rc > 512)
    return HX_UNSUPPORTED;
  Operation *s = NULL;
  for (int i = 0; i < 4; i++)
    if (!slots[i].used) {
      s = &slots[i];
      break;
    }
  if (!s)
    return HX_LIMIT;
  if (!started) {
    /* Higher priority than main: a polling managed scheduler must not starve
       native I/O. The worker only runs bounded native setup/waits, never C#. */
    k_work_queue_start(&queue, worker_stack,
                       K_THREAD_STACK_SIZEOF(worker_stack), -1, NULL);
    started = 1;
  }
  memset(s, 0, sizeof(*s));
  s->used = 1;
  s->config = config;
  s->device = device;
  s->kind = kind;
  s->address = address;
  s->wc = wc;
  s->rc = rc;
  s->op = op;
  s->bits = bits;
  if (wc)
    memcpy(s->tx, w, wc);
  k_work_init(&s->work, execute);
  int e = k_work_submit_to_queue(&queue, &s->work);
  if (e < 0) {
    s->used = 0;
    return hn_error(e);
  }
  *out = s;
  return 0;
}
int hx_async_poll(void *native, int *result, int *count) {
  Operation *s = native;
  if (!s || !s->used)
    return HX_HANDLE;
  uintptr_t lock = hx_irq_lock(0);
  int done = s->done;
  hx_irq_unlock(lock, 0);
  /* Handler publication alone is insufficient: the kernel still owns work
     until its post-handler bookkeeping has finished. */
  if (!done || k_work_busy_get(&s->work))
    return 0;
  *result = s->result;
  *count = s->count;
  s->used = 0;
  return 1;
}
void hx_async_read(void *native, void *read, int bytes) {
  Operation *s = native;
  if (read && bytes > 0 && bytes <= 512)
    memcpy(read, s->rx, bytes);
}
int hx_async_cancel(void *native) {
  Operation *s = native;
  if (!s || !s->used)
    return HX_HANDLE;
  uintptr_t lock = hx_irq_lock(0);
  s->cancel = 1;
  hx_irq_unlock(lock, 0);
  return 0;
}
