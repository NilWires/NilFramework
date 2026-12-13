"""Render the selected G4 SDK BSP; common validation lives in board_native_profiles."""
from board_profiles import REPO
from board_native_profiles import pin_number

def render(p,chip):
    spi=p['spi'][0] if p['spi'] else None;i2c=p['i2c'][0] if p['i2c'] else None
    claims=[*p['gpio'],*[b[s] for family,signals in [('spi',['sck','mosi','miso']),('i2c',['sda','scl'])] for b in p[family] for s in signals]]
    ports=sorted({v[1] for v in claims});allowed=[0]*8
    for value in claims:n=pin_number(value);allowed[n//32]|=1<<(n%32)
    h=['#ifndef NILFRAMEWORK_BOARD_CONFIG_H','#define NILFRAMEWORK_BOARD_CONFIG_H','#include "nilframework_port.h"',
       '#define HX_BOARD_CLOCK_HZ 16000000u',f'#define HX_BOARD_HAS_SPI {int(spi is not None)}',f'#define HX_BOARD_HAS_I2C {int(i2c is not None)}',
       'extern const HxPortConfig hex_board_devices_config;','int hex_board_init(void);','int hex_board_deinit(void);',
       '#ifndef NILFRAMEWORK_BOARD_BUS_MAP','int hex_board_spi_slot(int public_bus);','int hex_board_i2c_slot(int public_bus);','#endif','#endif']
    decl=[];dma=[];gpio_init={};gpio_deinit={};irq=[]
    for family,bus,signals in [('spi',spi,['sck','mosi','miso']),('i2c',i2c,['sda','scl'])]:
        if not bus:continue
        caps=chip[family][bus['instance']]
        if family=='spi':decl.append('static SPI_HandleTypeDef board_spi1={.Instance=SPI1,.Init={.CRCPolynomial=7}};')
        else:decl.append('static I2C_HandleTypeDef board_i2c1={.Instance=I2C1,.Init={.Timing='+caps['timings'][str(bus['frequencyHz'])]+'}};')
        for direction in ['tx','rx']:
            name='board_'+family+'_'+direction;decl.append('static DMA_HandleTypeDef '+name+';')
            dma.append((name,bus['dma'][direction],caps[direction+'Request'],'DMA_MEMORY_TO_PERIPH' if direction=='tx' else 'DMA_PERIPH_TO_MEMORY'))
        lines=[];deinit=[]
        for signal in signals:
            value=bus[signal];mask='GPIO_PIN_'+value[2:];port='GPIO'+value[1];af=caps[signal][value]
            lines.append('g.Pin='+mask+';g.Alternate=GPIO_AF'+str(af)+'_'+bus['instance']+';HAL_GPIO_Init('+port+ ',&g);')
            deinit.append('HAL_GPIO_DeInit('+port+','+mask+');')
        gpio_init[family]='\n'.join(lines);gpio_deinit[family]='\n'.join(deinit)
    for _,channel,_,_ in dma:irq.append((channel+'_IRQn',channel+'_IRQHandler','HAL_DMA_IRQHandler(&'+next(name for name,c,_,_ in dma if c==channel)+');'))
    if spi:irq.append(('SPI1_IRQn','SPI1_IRQHandler','if(board_spi1.State!=HAL_SPI_STATE_RESET)HAL_SPI_IRQHandler(&board_spi1);'))
    if i2c:irq += [('I2C1_EV_IRQn','I2C1_EV_IRQHandler','if(board_i2c1.State!=HAL_I2C_STATE_RESET)HAL_I2C_EV_IRQHandler(&board_i2c1);'),('I2C1_ER_IRQn','I2C1_ER_IRQHandler','if(board_i2c1.State!=HAL_I2C_STATE_RESET)HAL_I2C_ER_IRQHandler(&board_i2c1);')]
    exti_groups={}
    for value in claims:
        line=int(value[2:]);group=str(line) if line<5 else '9_5' if line<10 else '15_10';exti_groups.setdefault(group,set()).add(line)
    for group,lines in sorted(exti_groups.items()):irq.append(('EXTI'+group+'_IRQn','EXTI'+group+'_IRQHandler',''.join('HAL_GPIO_EXTI_IRQHandler(GPIO_PIN_'+str(n)+');' for n in sorted(lines))))
    spi_values=['{.sck=-1,.mosi=-1,.miso=-1}']*2;i2c_values=['{.sda=-1,.scl=-1}']*2
    if spi:spi_values[spi['slot']]='{.sck='+str(pin_number(spi['sck']))+',.mosi='+str(pin_number(spi['mosi']))+',.miso='+str(pin_number(spi['miso']))+',.instance=&board_spi1,.peripheral_hz=HX_BOARD_CLOCK_HZ}'
    if i2c:i2c_values[i2c['slot']]='{.sda='+str(pin_number(i2c['sda']))+',.scl='+str(pin_number(i2c['scl']))+',.instance=&board_i2c1,.speed=0}'
    config='const HxPortConfig hex_board_devices_config={.pin_count=256,.timeout_ms='+str(p['timeoutMs'])+',.allowed={'+','.join(str(n)+'u' for n in allowed)+'},.spi={'+','.join(spi_values)+'},.i2c={'+','.join(i2c_values)+'},.ports={'+','.join('['+str(ord(port)-65)+']=GPIO'+port for port in ports)+'}};'
    busmap='\n'.join('int hex_board_'+family+'_slot(int bus){switch(bus){'+''.join('case '+str(b['busId'])+':return '+str(b['slot'])+';' for b in p[family])+'default:return -1;}}' for family in ['spi','i2c'])
    values={'DECLARATIONS':'\n'.join(decl),'CONFIG':config,'BUS_MAP':busmap,'GPIO_CLOCKS':'\n'.join('__HAL_RCC_GPIO'+port+'_CLK_ENABLE();' for port in ports),
            'DMA_INIT':'\n'.join('if(board_dma_setup(&'+name+','+channel+','+request+','+direction+')!=HAL_OK)goto failed;' for name,channel,request,direction in dma),
            'DMA_DEINIT':'\n'.join('if('+name+'.Instance && HAL_DMA_DeInit(&'+name+')!=HAL_OK)failed=1;' for name,_,_,_ in dma),
            'IRQ_ENABLE':'\n'.join('HAL_NVIC_ClearPendingIRQ('+number+');HAL_NVIC_SetPriority('+number+',5,0);'+('' if number.startswith(('SPI','I2C')) else 'HAL_NVIC_EnableIRQ('+number+');') for number,_,_ in irq),
            'IRQ_DISABLE':'\n'.join('HAL_NVIC_DisableIRQ('+number+');HAL_NVIC_ClearPendingIRQ('+number+');' for number,_,_ in irq),
            'IRQ_HANDLERS':'\n'.join('void '+name+'(void){if(board_state==1){'+body+'}}' for _,name,body in irq),
            'SPI_GPIO_INIT':gpio_init.get('spi',''),'SPI_GPIO_DEINIT':gpio_deinit.get('spi',''),'I2C_GPIO_INIT':gpio_init.get('i2c',''),'I2C_GPIO_DEINIT':gpio_deinit.get('i2c','')}
    native=(REPO/'platforms/stm32/boards/g4.c.in').read_text()
    for key,value in values.items():native=native.replace('@'+key+'@',value)
    cmake='set(NILFRAMEWORK_BOARD_PLATFORM STM32)\nset(NILFRAMEWORK_STM32_FAMILY G4)\nset(NILFRAMEWORK_BOARD_CHIP STM32G491xx)\nset(NILFRAMEWORK_BOARD_BUS_MAP 1)\nset(NILFRAMEWORK_BOARD_FLASH_BYTES '+str(chip['memory']['flashBytes'])+')\nset(NILFRAMEWORK_BOARD_MAIN_RAM_BYTES '+str(chip['memory']['mainRamBytes'])+')\n'
    constants='NILFRAMEWORK_STM32;NILFRAMEWORK_STM32_G4;NILFRAMEWORK_STM32_NATIVE_BSP;NILFRAMEWORK_BOARD_'+p['id'].upper().replace('-','_')
    props='<Project><PropertyGroup><NilFrameworkPlatform Condition="\'$(NilFrameworkPlatform)\' == \'\'">STM32</NilFrameworkPlatform><NilFrameworkStm32Family>G4</NilFrameworkStm32Family><DefineConstants>$(DefineConstants);'+constants+'</DefineConstants></PropertyGroup><Target Name="ValidateBoardPlatform" BeforeTargets="PrepareForBuild"><Error Condition="\'$(NilFrameworkPlatform)\' != \'STM32\'" Text="Selected board conflicts with NilFrameworkPlatform" /></Target></Project>\n'
    return {'board_config.h':'\n'.join(h)+'\n','board_config.c':native,'board.cmake':cmake,'Board.props':props}
