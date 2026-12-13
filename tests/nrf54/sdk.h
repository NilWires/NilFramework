#ifndef NRF54_MODEL_SDK_H
#define NRF54_MODEL_SDK_H
#include <stddef.h>
#include <stdint.h>
#define CONTAINER_OF(p, t, m) ((t *)((char *)(p) - offsetof(t, m)))
struct device {
  const void *config;
  int id;
};
struct pinctrl_dev_config {
  int id;
};
#define MODEL_PIN_NAME_(n) model_pins_##n
#define MODEL_PIN_NAME(n) MODEL_PIN_NAME_(n)
#define PINCTRL_DT_DEFINE(n)                                                   \
  static const struct pinctrl_dev_config MODEL_PIN_NAME(n) = {1}
#define PINCTRL_DT_DEV_CONFIG_GET(n) (&MODEL_PIN_NAME(n))
#define PINCTRL_STATE_DEFAULT 0
int pinctrl_apply_state(const struct pinctrl_dev_config *, uint8_t);
enum { PM_DEVICE_ACTION_RESUME, PM_DEVICE_ACTION_SUSPEND };
int pm_device_action_run(const struct device *, int);
static inline int device_is_ready(const struct device *d) {
  return d && d->id >= 0;
}
typedef uint32_t gpio_flags_t;
typedef uint32_t gpio_port_pins_t;
struct gpio_driver_config {
  uint32_t port_pin_mask;
};
struct gpio_callback {
  void (*handler)(const struct device *, struct gpio_callback *,
                  gpio_port_pins_t);
  uint32_t mask;
};
enum {
  GPIO_INPUT = 1,
  GPIO_OUTPUT_LOW = 2,
  GPIO_OUTPUT_HIGH = 4,
  GPIO_PULL_DOWN = 8,
  GPIO_PULL_UP = 16,
  GPIO_OPEN_DRAIN = 32,
  GPIO_DISCONNECTED = 0,
  GPIO_INT_EDGE_BOTH = 3,
  GPIO_INT_EDGE_RISING = 1,
  GPIO_INT_EDGE_FALLING = 2,
  GPIO_INT_DISABLE = 0
};
int gpio_pin_configure(const struct device *, int, gpio_flags_t);
int gpio_pin_get_raw(const struct device *, int);
int gpio_pin_set_raw(const struct device *, int, int);
void gpio_init_callback(struct gpio_callback *,
                        void (*)(const struct device *, struct gpio_callback *,
                                 gpio_port_pins_t),
                        gpio_port_pins_t);
int gpio_add_callback(const struct device *, struct gpio_callback *);
int gpio_remove_callback(const struct device *, struct gpio_callback *);
int gpio_pin_interrupt_configure(const struct device *, int, gpio_flags_t);
#define SPI_OP_MODE_MASTER 1
#define SPI_WORD_SET(n) ((n) << 8)
#define SPI_MODE_CPHA 2
#define SPI_MODE_CPOL 4
struct spi_config {
  uint32_t frequency, operation;
};
struct spi_buf {
  void *buf;
  size_t len;
};
struct spi_buf_set {
  const struct spi_buf *buffers;
  size_t count;
};
int spi_transceive(const struct device *, const struct spi_config *,
                   const struct spi_buf_set *, const struct spi_buf_set *);
enum {
  I2C_MODE_CONTROLLER = 1,
  I2C_SPEED_STANDARD = 1,
  I2C_SPEED_FAST = 2,
  I2C_MSG_WRITE = 0,
  I2C_MSG_READ = 1,
  I2C_MSG_STOP = 2,
  I2C_MSG_RESTART = 4
};
#define I2C_SPEED_SET(n) ((n) << 4)
struct i2c_msg {
  uint8_t *buf;
  uint32_t len;
  uint16_t flags;
};
int i2c_configure(const struct device *, uint32_t);
int i2c_transfer(const struct device *, struct i2c_msg *, uint8_t, uint16_t);
unsigned irq_lock(void);
void irq_unlock(unsigned);
int k_is_in_isr(void);
int64_t k_uptime_ticks(void);
int64_t k_uptime_get(void);
static inline int64_t k_ticks_to_us_floor64(int64_t ticks) {
  return ticks * 1000;
}
void k_msleep(int);
void k_busy_wait(uint32_t);
void k_yield(void);
struct k_work {
  void (*handler)(struct k_work *);
  int busy;
};
struct k_work_q {
  int unused;
};
#define K_THREAD_STACK_DEFINE(n, s) static uint8_t n[s]
#define K_THREAD_STACK_SIZEOF(n) sizeof(n)
void k_work_queue_start(struct k_work_q *, void *, size_t, int, void *);
void k_work_init(struct k_work *, void (*)(struct k_work *));
int k_work_submit_to_queue(struct k_work_q *, struct k_work *);
int k_work_busy_get(struct k_work *);
struct k_poll_signal {
  unsigned signaled;
  int result;
};
struct k_poll_event {
  struct k_poll_signal *signal;
};
#define K_POLL_TYPE_SIGNAL 1
#define K_POLL_MODE_NOTIFY_ONLY 1
#define K_POLL_EVENT_INITIALIZER(t, m, s) {s}
#define K_MSEC(n) (n)
void k_poll_signal_init(struct k_poll_signal *);
void k_poll_signal_check(struct k_poll_signal *, unsigned *, int *);
int k_poll(struct k_poll_event *, int, int);
enum {
  ADC_GAIN_1_4 = 1,
  ADC_REF_INTERNAL = 1,
  ADC_ACQ_TIME_DEFAULT = 0,
  NRF_SAADC_AIN0 = 1
};
struct adc_channel_cfg {
  int gain, reference, acquisition_time, channel_id, input_positive;
};
struct adc_sequence {
  uint32_t channels;
  void *buffer;
  size_t buffer_size;
  uint8_t resolution;
};
int adc_channel_setup(const struct device *, const struct adc_channel_cfg *);
int adc_read_async(const struct device *, const struct adc_sequence *,
                   struct k_poll_signal *);
int pwm_get_cycles_per_sec(const struct device *, uint32_t, uint64_t *);
int pwm_set_cycles(const struct device *, uint32_t, uint32_t, uint32_t,
                   uint32_t);
enum {
  UART_RX_RDY,
  UART_RX_BUF_REQUEST,
  UART_RX_BUF_RELEASED,
  UART_RX_DISABLED,
  UART_RX_STOPPED,
  UART_TX_DONE,
  UART_TX_ABORTED
};
enum {
  UART_CFG_PARITY_NONE,
  UART_CFG_STOP_BITS_1,
  UART_CFG_DATA_BITS_8,
  UART_CFG_FLOW_CTRL_NONE
};
struct uart_config {
  uint32_t baudrate;
  int parity, stop_bits, data_bits, flow_ctrl;
};
struct uart_event {
  int type;
  union {
    struct {
      uint8_t *buf;
      size_t offset, len;
    } rx;
    struct {
      uint8_t *buf;
    } rx_buf;
  } data;
};
typedef void (*uart_callback_t)(const struct device *, struct uart_event *,
                                void *);
int uart_configure(const struct device *, const struct uart_config *);
int uart_callback_set(const struct device *, uart_callback_t, void *);
int uart_rx_enable(const struct device *, uint8_t *, size_t, int32_t);
int uart_rx_buf_rsp(const struct device *, uint8_t *, size_t);
int uart_rx_disable(const struct device *);
int uart_tx(const struct device *, const uint8_t *, size_t, int32_t);
int uart_tx_abort(const struct device *);
extern int sdk_fail, sdk_adc_hold, sdk_uart_hold, sdk_work_hold, sdk_stop_count;
void sdk_pump(void);
void sdk_complete_adc(void);
extern struct device sdk_gpio[3], sdk_spi, sdk_i2c, sdk_uart, sdk_adc, sdk_pwm;
#endif
