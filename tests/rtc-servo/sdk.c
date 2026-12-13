#define pwm_init fixture_pwm_init
#include "../analog/sdk.c"
#undef pwm_init
static unsigned divider;
void pwm_init(uint slice,pwm_config*c,bool enabled){divider=c->div;fixture_pwm_init(slice,c,enabled);}
int servo_model_pulse(void){return(int)((uint64_t)(unsigned)model_pwm_level(2)*divider*1000000u/(125000000u*16u));}
