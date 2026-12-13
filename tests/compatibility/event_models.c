/* GPIO/time/ADC signal model, driven only by explicit virtual-time inputs. */
#define hex_gpio_irq_configure polling_irq_configure
#define hex_gpio_count polling_gpio_count
#define hex_gpio_supported polling_gpio_supported
#define hex_gpio_open polling_gpio_open
#define hex_gpio_close polling_gpio_close
#define hex_gpio_read polling_gpio_read
#define hex_gpio_write polling_gpio_write
#define hex_gpio_mode polling_gpio_mode
#define device_simulator_reset polling_reset
#define device_simulator_finish polling_finish
#include "sensor_models.c"
#undef hex_gpio_irq_configure
#undef hex_gpio_count
#undef hex_gpio_supported
#undef hex_gpio_open
#undef hex_gpio_close
#undef hex_gpio_read
#undef hex_gpio_write
#undef hex_gpio_mode
#undef device_simulator_reset
#undef device_simulator_finish
#include "../../framework/native/nilframework_irq_queue.h"
static HexIrqQueue queue;
static int pin_open[48],pin_mode[48],pin_value[48],asserted,qualifying;
void device_simulator_reset(void) { polling_reset(); queue=(HexIrqQueue){0}; asserted=qualifying=0; for(int i=0;i<48;i++) pin_open[i]=pin_mode[i]=pin_value[i]=0; }
int device_simulator_finish(void) { for(int i=0;i<48;i++) if(pin_open[i] || queue.mask[i]) return -1; return polling_finish(); }
int32_t hex_gpio_count(void) { return 48; }
int32_t hex_gpio_supported(int32_t pin,int32_t m) { return pin>=0 && pin<48 && m>=0 && m<8; }
int32_t hex_gpio_open(int32_t pin,int32_t m) { if(!hex_gpio_supported(pin,m) || pin_open[pin]) return bad(); pin_open[pin]=1; pin_mode[pin]=m; pin_value[pin]=m==2; emit(10);emit(pin);emit(m);return 0; }
int32_t hex_gpio_close(int32_t pin) { if(pin<0 || pin>=48 || !pin_open[pin]) return bad(); pin_open[pin]=0; (void)hex_irq_configure(&queue,pin,0); emit(11);emit(pin);return 0; }
int32_t hex_gpio_read(int32_t pin) { if(pin<0 || pin>=48 || !pin_open[pin]) return bad(); return pin_value[pin]; }
int32_t hex_gpio_write(int32_t pin,int32_t value) { if(pin<0 || pin>=48 || !pin_open[pin]) return bad(); pin_value[pin]=value!=0; return 0; }
int32_t hex_gpio_mode(int32_t pin,int32_t m) { if(!hex_gpio_supported(pin,m) || !pin_open[pin]) return bad(); pin_mode[pin]=m; return 0; }
int32_t hex_gpio_irq_configure(int32_t pin,int32_t events) { if(pin<0 || pin>=48 || !pin_open[pin] || (events && pin_mode[pin]>2)) return bad(); int result=hex_irq_configure(&queue,pin,events); emit(12);emit(pin);emit(events);return result; }
int32_t hex_gpio_irq_poll(int32_t *pin,int32_t *edge,int32_t *generation) { return hex_irq_poll(&queue,pin,edge,generation); }
int32_t hex_gpio_irq_poll_timed(int32_t *pin,int32_t *edge,int32_t *generation,int64_t *timestamp) { return hex_irq_poll_timed(&queue,pin,edge,generation,timestamp); }
int32_t hex_gpio_irq_dropped(void) { return queue.dropped; }
int64_t hex_clock_ticks(void) { return (int64_t)elapsed*10; }
void model_advance(int32_t us) { if(us<0) { (void)bad();return; } elapsed+=(uint32_t)us; emit(13);emit(us); }
void model_edge(int32_t pin,int32_t edge) { if(pin<0 || pin>=48 || !pin_open[pin] || (edge!=1 && edge!=2)) { (void)bad();return; } pin_value[pin]=edge==1; hex_irq_push_at(&queue,pin,edge,(int64_t)elapsed*10); emit(14);emit(pin);emit(edge); }
void model_convert(int32_t value) {
    raw=(int16_t)value; emit(15);emit(raw);
    if(!opened || (config&3)==3 || !pin_open[17]) return;
    if(threshold_low==0x7fff && threshold_high==0x8000) { model_edge(17,(config&8) ? 1 : 2); model_edge(17,(config&8) ? 2 : 1); return; }
    int outside=(config&16) ? raw<(int16_t)threshold_low || raw>(int16_t)threshold_high : raw>(int16_t)threshold_high;
    if(outside) qualifying++; else qualifying=0;
    int active=asserted;
    if(qualifying>=(1<<((unsigned)config&3))) active=1;
    else if(!(config&4) && ((config&16) ? !outside : raw<(int16_t)threshold_low)) active=0;
    if(active!=asserted) { asserted=active; model_edge(17,(active==((config&8)!=0)) ? 1 : 2); }
}
