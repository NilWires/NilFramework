"""Generate fixed, explicitly catalogued STM32 SDK fixtures; no managed board API."""
from peripheral_boards import pin
def render(p):
 f=p['family'];s=p['spi'];i=p['i2c'];u=p['uart'];a=p['adc'];w=p['pwm'];modern=f!='F4';clock=p['clockHz']
 claims=[*p['gpio'],*s['pins'],*i['pins'],a['pin'],w['pin'],*u['pins']];ports=sorted({v[1] for v in claims});allowed=[0]*8
 for value in claims:n=pin(value);allowed[n//32]|=1<<(n%32)
 def gpio(values,af,mode):return ''.join('g.Pin=GPIO_PIN_'+v[2:]+';g.Alternate='+str(af)+';HAL_GPIO_Init(GPIO'+v[1]+',&g);' for v in values)
 spi=s['instance'];uart=u['instance'];timer=w['instance'];dm=[]
 for family,b in [('spi',s),('i2c',i)]:
  for index,direction in enumerate(['tx','rx']):dm.append((family+'_'+direction,b['dma'][index],b['request'][index],direction))
 irq={}
 def handler(number,body):irq.setdefault(number,[]).append(body)
 for name,channel,req,direction in dm:
  group=channel
  if f=='G0':group='DMA1_Channel1' if channel.endswith('1') else 'DMA1_Channel2_3' if channel.endswith(('2','3')) else 'DMA1_Ch4_7_DMAMUX1_OVR'
  handler(group,'HAL_DMA_IRQHandler(&'+name+');')
 handler(spi,'HAL_SPI_IRQHandler(&spi_handle);')
 if f=='G0':handler('I2C1','HAL_I2C_EV_IRQHandler(&i2c_handle);HAL_I2C_ER_IRQHandler(&i2c_handle);')
 else:handler('I2C1_EV','HAL_I2C_EV_IRQHandler(&i2c_handle);');handler('I2C1_ER','HAL_I2C_ER_IRQHandler(&i2c_handle);')
 handler(uart,'HAL_UART_IRQHandler(&uart_handle);')
 exti_seen=set()
 for value in claims:
  n=int(value[2:])
  if n in exti_seen:continue
  exti_seen.add(n);group=('0_1' if n<2 else '2_3' if n<4 else '4_15') if f=='G0' else str(n) if n<5 else '9_5' if n<10 else '15_10'
  handler('EXTI'+group,'HAL_GPIO_EXTI_IRQHandler(GPIO_PIN_'+str(n)+');')
 h='''#ifndef NILFRAMEWORK_BOARD_CONFIG_H
#define NILFRAMEWORK_BOARD_CONFIG_H
#include "nilframework_port.h"
#include "nilframework_analog.h"
#include "nilframework_uart.h"
extern const HxPortConfig hex_board_devices_config;
int hex_board_init(void);int hex_board_deinit(void);
int hex_board_spi_slot(int);int hex_board_i2c_slot(int);
extern unsigned char __hex_dma_start, __hex_dma_end;
#if defined(NILFRAMEWORK_STM32_H7)
#define NILFRAMEWORK_STM32_DMA_BEGIN ((uintptr_t)&__hex_dma_start)
#define NILFRAMEWORK_STM32_DMA_END ((uintptr_t)&__hex_dma_end)
#endif
#endif
'''
 h+='\n'+''.join('#define '+k+' '+str(v)+'\n' for k,v in {'FIXTURE_CLOCK_HZ':clock,'FIXTURE_LED':pin(p['gpio'][0]),'FIXTURE_CS':pin(p['gpio'][1]),'FIXTURE_INPUT':pin(p['gpio'][2]),'FIXTURE_SPI_BUS':s['busId'],'FIXTURE_I2C_BUS':1,'FIXTURE_ADC_PIN':pin(a['pin']),'FIXTURE_PWM_PIN':pin(w['pin']),'FIXTURE_UART_TX':pin(u['pins'][0]),'FIXTURE_UART_RX':pin(u['pins'][1]),'FIXTURE_SPI_AF':s['af'],'FIXTURE_I2C_AF':i['af'],'FIXTURE_UART_AF':u['af'],'FIXTURE_PWM_AF':w['af'],'FIXTURE_ADC_CHANNEL':'ADC_CHANNEL_'+str(a['channel'])}.items())
 # Force descriptor bounds into the H7 backend compilation too.
 decl='static SPI_HandleTypeDef spi_handle={.Instance='+spi+',.Init={.CRCPolynomial=7}};\nstatic I2C_HandleTypeDef i2c_handle={.Instance=I2C1'+(',.Init={.Timing='+i['timing']+'}' if modern else '')+'};\nstatic UART_HandleTypeDef uart_handle={.Instance='+uart+'};\nstatic ADC_HandleTypeDef adc_handle={.Instance=ADC1};\nstatic TIM_HandleTypeDef pwm_handle={.Instance='+timer+'};\n'
 decl+=''.join('static DMA_HandleTypeDef '+name+';\n' for name,_,_,_ in dm)
 dma=''
 for name,channel,request,direction in dm:
  dma+=name+'.Instance='+channel+';'+name+'.Init.'+('Request' if modern else 'Channel')+'='+request+';'+name+'.Init.Direction='+('DMA_MEMORY_TO_PERIPH' if direction=='tx' else 'DMA_PERIPH_TO_MEMORY')+';'+name+'.Init.PeriphInc=DMA_PINC_DISABLE;'+name+'.Init.MemInc=DMA_MINC_ENABLE;'+name+'.Init.PeriphDataAlignment=DMA_PDATAALIGN_BYTE;'+name+'.Init.MemDataAlignment=DMA_MDATAALIGN_BYTE;'+name+'.Init.Mode=DMA_NORMAL;'+name+'.Init.Priority=DMA_PRIORITY_LOW;'
  if f in ['F4','H7']:dma+=name+'.Init.FIFOMode=DMA_FIFOMODE_DISABLE;'
  dma+=name+'_ready=1;if(HAL_DMA_Init(&'+name+')!=HAL_OK)goto failed;\n'
 clocks='''RCC_OscInitTypeDef o={0};RCC_ClkInitTypeDef c={0};
o.OscillatorType=RCC_OSCILLATORTYPE_HSI;o.HSIState=RCC_HSI_ON;o.HSICalibrationValue=RCC_HSICALIBRATION_DEFAULT;o.PLL.PLLState=RCC_PLL_NONE;
if(HAL_RCC_OscConfig(&o)!=HAL_OK)return HX_IO;
c.ClockType=RCC_CLOCKTYPE_SYSCLK|RCC_CLOCKTYPE_HCLK|RCC_CLOCKTYPE_PCLK1;
c.SYSCLKSource=RCC_SYSCLKSOURCE_HSI;c.AHBCLKDivider=RCC_SYSCLK_DIV1;c.APB1CLKDivider=RCC_HCLK_DIV1;
'''
 if f!='G0':clocks+='c.ClockType|=RCC_CLOCKTYPE_PCLK2;c.APB2CLKDivider=RCC_HCLK_DIV1;\n'
 if f=='H7':clocks+='c.ClockType|=RCC_CLOCKTYPE_D1PCLK1|RCC_CLOCKTYPE_D3PCLK1;c.SYSCLKDivider=RCC_SYSCLK_DIV1;c.APB3CLKDivider=RCC_APB3_DIV1;c.APB4CLKDivider=RCC_APB4_DIV1;\n'
 clocks+='if(HAL_RCC_ClockConfig(&c,FLASH_LATENCY_0)!=HAL_OK || SystemCoreClock!='+str(clock)+')return HX_IO;\n'
 if f=='G4':clocks+='__HAL_RCC_PWR_CLK_ENABLE();HAL_PWREx_DisableUCPDDeadBattery();\n'
 if f in ['G0','G4']:clocks+='RCC_PeriphCLKInitTypeDef k={0};k.PeriphClockSelection=RCC_PERIPHCLK_I2C1;k.I2c1ClockSelection=RCC_I2C1CLKSOURCE_HSI;if(HAL_RCCEx_PeriphCLKConfig(&k)!=HAL_OK)return HX_IO;\n'
 if f=='H7':clocks+='RCC_PeriphCLKInitTypeDef k={0};k.PeriphClockSelection=RCC_PERIPHCLK_I2C1|RCC_PERIPHCLK_SPI1|RCC_PERIPHCLK_ADC|RCC_PERIPHCLK_CKPER;k.I2c123ClockSelection=RCC_I2C123CLKSOURCE_HSI;k.Spi123ClockSelection=RCC_SPI123CLKSOURCE_CLKP;k.AdcClockSelection=RCC_ADCCLKSOURCE_CLKP;k.CkperClockSelection=RCC_CLKPSOURCE_HSI;if(HAL_RCCEx_PeriphCLKConfig(&k)!=HAL_OK)return HX_IO;\n'
 adc='adc_handle.Init.Resolution=ADC_RESOLUTION_12B;adc_handle.Init.ScanConvMode=ADC_SCAN_DISABLE;adc_handle.Init.EOCSelection=ADC_EOC_SINGLE_CONV;adc_handle.Init.ExternalTrigConv=ADC_SOFTWARE_START;adc_handle.Init.ExternalTrigConvEdge=ADC_EXTERNALTRIGCONVEDGE_NONE;adc_handle.Init.NbrOfConversion=1;'
 if f=='H7':adc+='adc_handle.Init.ClockPrescaler=ADC_CLOCK_ASYNC_DIV4;adc_handle.Init.ConversionDataManagement=ADC_CONVERSIONDATA_DR;adc_handle.Init.LeftBitShift=ADC_LEFTBITSHIFT_NONE;'
 else:adc+='adc_handle.Init.ClockPrescaler='+('ADC_CLOCK_SYNC_PCLK_DIV4' if f=='F4' else 'ADC_CLOCK_SYNC_PCLK_DIV2')+';adc_handle.Init.DataAlign=ADC_DATAALIGN_RIGHT;'
 if f=='F4':adc=adc.replace('ADC_SCAN_DISABLE','DISABLE')
 if f=='G0':adc+='adc_handle.Init.SamplingTimeCommon1=ADC_SAMPLETIME_160CYCLES_5;adc_handle.Init.TriggerFrequencyMode=ADC_TRIGGER_FREQ_LOW;'
 if modern:adc+='adc_handle.Init.Overrun=ADC_OVR_DATA_PRESERVED;'
 adc+='adc_ready=1;if(HAL_ADC_Init(&adc_handle)!=HAL_OK)goto failed;'
 if f=='G0':adc+='if(HAL_ADCEx_Calibration_Start(&adc_handle)!=HAL_OK)goto failed;'
 if f=='G4':adc+='if(HAL_ADCEx_Calibration_Start(&adc_handle,ADC_SINGLE_ENDED)!=HAL_OK)goto failed;'
 if f=='H7':adc+='if(HAL_ADCEx_Calibration_Start(&adc_handle,ADC_CALIB_OFFSET,ADC_SINGLE_ENDED)!=HAL_OK)goto failed;'
 portconfig='const HxPortConfig hex_board_devices_config={.pin_count=256,.timeout_ms=100,.allowed={'+','.join(str(n)+'u' for n in allowed)+'},.ports={'+','.join('['+str(ord(v)-65)+']=GPIO'+v for v in ports)+'},.spi={{'+','.join(str(pin(v)) for v in s['pins'])+',&spi_handle,'+str(clock)+'},{-1,-1,-1,NULL,0}},.i2c={{'+','.join(str(pin(v)) for v in i['pins'])+',&i2c_handle,0},{-1,-1,NULL,0}}};'
 native='#include "board_config.h"\n#include "nilframework_stm32_hal.h"\n'+decl+portconfig+'\nstatic int state,port_ready,analog_ready,uart_ready,adc_ready,pwm_ready;\n'+''.join('static int '+name+'_ready;\n' for name,_,_,_ in dm)
 native+='static const HexAdcRoute adc_route={'+str(pin(a['pin']))+',0,'+str(a['channel'])+',&adc_handle};\nstatic const HexPwmRoute pwm_route={.pin='+str(pin(w['pin']))+',.chip=0,.channel=0,.hardware_channel=TIM_CHANNEL_1,.instance=&pwm_handle,.clock_hz='+str(clock)+',.alternate='+str(w['af'])+'};\nstatic const HexUartRoute uart_route={.unit=1,.tx='+str(pin(u['pins'][0]))+',.rx='+str(pin(u['pins'][1]))+',.rts=-1,.cts=-1,.instance=&uart_handle,.alternate='+str(u['af'])+',.clock_hz='+str(clock)+'};\n'
 native+='int hex_board_spi_slot(int n){return n=='+str(s['busId'])+'?0:-1;}int hex_board_i2c_slot(int n){return n==1?0:-1;}\n'
 native+='int hex_board_init(void){if(state)return state==1?HX_BUSY:HX_CLEANUP;state=-1;if(HAL_Init()!=HAL_OK)goto failed;'+clocks.replace('return HX_IO;','goto failed;')
 native+='__HAL_RCC_SYSCFG_CLK_ENABLE();'+''.join('__HAL_RCC_GPIO'+v+'_CLK_ENABLE();' for v in ports)
 native+='__HAL_RCC_DMA1_CLK_ENABLE();'+('__HAL_RCC_DMAMUX1_CLK_ENABLE();' if f=='G4' else '__HAL_RCC_DMA2_CLK_ENABLE();' if f=='F4' else '')
 native+=dma+'__HAL_RCC_'+timer+'_CLK_ENABLE();'+adc
 if f=='G0':native+='__HAL_RCC_TIM2_CLK_ENABLE();TIM2->PSC=15;TIM2->ARR=0xffffffff;TIM2->EGR=TIM_EGR_UG;TIM2->CR1=TIM_CR1_CEN;'
 else:native+='CoreDebug->DEMCR|=CoreDebug_DEMCR_TRCENA_Msk;DWT->CTRL|=DWT_CTRL_CYCCNTENA_Msk;'
 native+='if(hex_port_init(&hex_board_devices_config))goto failed;port_ready=1;const HexAnalogConfig ac={1,&adc_route,1,&pwm_route,1,100};if(hex_analog_init(&ac))goto failed;analog_ready=1;const HexUartConfig uc={1,&uart_route,1};if(hex_uart_init(&uc))goto failed;uart_ready=1;state=1;'
 native+=''.join('HAL_NVIC_SetPriority('+n+'_IRQn,2,0);HAL_NVIC_ClearPendingIRQ('+n+'_IRQn);HAL_NVIC_EnableIRQ('+n+'_IRQn);' for n in irq)+'return 0;failed:return hex_board_deinit()?HX_CLEANUP:HX_IO;}\n'
 native+='int hex_board_deinit(void){if(!state)return 0;int e;if(uart_ready){e=hex_uart_deinit();if(e)return e;uart_ready=0;}if(analog_ready){e=hex_analog_deinit();if(e)return e;analog_ready=0;}if(port_ready){e=hex_port_deinit();if(e)return e;port_ready=0;}state=-1;'
 native+=''.join('HAL_NVIC_DisableIRQ('+n+'_IRQn);HAL_NVIC_ClearPendingIRQ('+n+'_IRQn);' for n in irq)
 native+='if(pwm_ready){if(HAL_TIM_PWM_DeInit(&pwm_handle)!=HAL_OK)return HX_CLEANUP;pwm_ready=0;}if(adc_ready){if(HAL_ADC_DeInit(&adc_handle)!=HAL_OK)return HX_CLEANUP;adc_ready=0;}'+''.join('if('+n+'_ready){if(HAL_DMA_DeInit(&'+n+')!=HAL_OK)return HX_CLEANUP;'+n+'_ready=0;}' for n,_,_,_ in dm)+('TIM2->CR1=0;__HAL_RCC_TIM2_CLK_DISABLE();' if f=='G0' else '')+'state=0;return 0;}\n'
 for family,instance,handle,b,mode in [('SPI',spi,'spi_handle',s,'GPIO_MODE_AF_PP'),('I2C','I2C1','i2c_handle',i,'GPIO_MODE_AF_OD'),('UART',uart,'uart_handle',u,'GPIO_MODE_AF_PP')]:
  typ='UART' if family=='UART' else family
  native+='void HAL_'+family+'_MspInit('+typ+'_HandleTypeDef *h){if(h!=&'+handle+')return;__HAL_RCC_'+instance+'_CLK_ENABLE();GPIO_InitTypeDef g={.Mode='+mode+',.Pull='+('GPIO_PULLUP' if family!='SPI' else 'GPIO_NOPULL')+',.Speed=GPIO_SPEED_FREQ_HIGH};'+gpio(b['pins'],b['af'],mode)
  if family!='UART':native+='__HAL_LINKDMA(h,hdmatx,'+family.lower()+'_tx);__HAL_LINKDMA(h,hdmarx,'+family.lower()+'_rx);'
  native+='}\nvoid HAL_'+family+'_MspDeInit('+typ+'_HandleTypeDef *h){if(h!=&'+handle+')return;__HAL_RCC_'+instance+'_CLK_DISABLE();'+''.join('HAL_GPIO_DeInit(GPIO'+v[1]+',GPIO_PIN_'+v[2:]+');' for v in b['pins'])+'}\n'
 native+='void HAL_ADC_MspInit(ADC_HandleTypeDef *h){(void)h;'+('__HAL_RCC_ADC12_CLK_ENABLE();' if f in ['G4','H7'] else '__HAL_RCC_ADC_CLK_ENABLE();' if f=='G0' else '__HAL_RCC_ADC1_CLK_ENABLE();')+'}\n'
 native+='void HAL_TIM_PWM_MspInit(TIM_HandleTypeDef *h){if(h==&pwm_handle)pwm_ready=1;}\n'
 native+='void HAL_UART_RxCpltCallback(UART_HandleTypeDef *h){hex_stm32_uart_rx_complete(h);}void HAL_UART_ErrorCallback(UART_HandleTypeDef *h){hex_stm32_uart_error(h);}\n'
 cb='void HAL_GPIO_EXTI_Callback(uint16_t mask){if(state==1)hex_stm32_gpio_exti(mask);}\n'
 if f=='G0':cb='void HAL_GPIO_EXTI_Rising_Callback(uint16_t mask){if(state==1)hex_stm32_gpio_exti(mask);}void HAL_GPIO_EXTI_Falling_Callback(uint16_t mask){if(state==1)hex_stm32_gpio_exti(mask);}\n'
 native+=cb+'void SysTick_Handler(void){HAL_IncTick();}\n'+''.join('void '+n+'_IRQHandler(void){if(state==1){'+''.join(bodies)+'}}\n' for n,bodies in irq.items())
 counter='TIM2->CNT' if f=='G0' else 'DWT->CYCCNT';scale=1 if f=='G0' else clock//1000000
 native+='int32_t hex_stm32_delay_us(int32_t us,int32_t yield){(void)yield;if(us<0 || __get_IPSR() || __get_PRIMASK())return HX_ARGUMENT;if(state!=1)return HX_UNSUPPORTED;while(us){uint32_t part=us>1000000?1000000:(uint32_t)us;uint32_t start='+counter+';while((uint32_t)('+counter+'-start)<part*'+str(scale)+'){}us-=part;}return 0;}\n'
 constants='using NilFramework.Hardware;\nnamespace NilFramework.Samples.PeripheralFixture;public static partial class Program {private const int Led=Pins.'+p['gpio'][0]+',Cs=Pins.'+p['gpio'][1]+',Input=Pins.'+p['gpio'][2]+',Pwm=Pins.'+w['pin']+',SpiBus='+str(s['busId'])+',I2cBus=1;}\n'
 return {'board_config.h':h,'board_config.c':native,'Fixture.cs':constants}
