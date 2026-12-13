"""Private sample configuration, not a public hardware API or board class."""
from pathlib import Path
from board_profiles import REPO,require

def generate(profile,output):
    require(not Path(output).resolve().is_relative_to(REPO),'Generated outputs must stay outside checkout')
    require('Led' in profile['gpio'],'DevicesDemo requires an application Led connection')
    spi=next((x for x in profile['spi'] if x['name']=='Display'),None)
    i2c=next((x for x in profile['i2c'] if x['name']=='Sensors'),None)
    require(spi is not None and i2c is not None,'DevicesDemo application wiring is missing')
    device=next((x for x in spi['devices'] if x['name']=='Screen'),None)
    sensor=next((x for x in i2c['devices'] if x['name']=='Adc'),None)
    require(device is not None and device['bits']==8 and sensor is not None,'DevicesDemo requires 8-bit SPI and an I2C address')
    values={'LedPin':profile['gpio']['Led'],'SpiBus':spi['controller'],'SpiCs':device['cs'],'SpiClock':device['clockHz'],'SpiBits':device['bits'],'I2cBus':i2c['controller'],'I2cAddress':sensor['address']}
    lines=['// Generated private application settings. Public API is System.Device.*.','namespace NilFramework.Samples.DevicesDemo;','public static partial class Program {']
    lines += [f'    private const int {name}={value};' for name,value in values.items()]
    lines += [f'    private const System.Device.Spi.SpiMode SpiModeValue=(System.Device.Spi.SpiMode){device["mode"]};',f'    private const System.Device.I2c.I2cBusSpeed I2cSpeed=(System.Device.I2c.I2cBusSpeed){0 if i2c["frequencyHz"]==100000 else 1};','}']
    path=Path(output);path.parent.mkdir(parents=True,exist_ok=True);data=('\n'.join(lines)+'\n').encode()
    if not path.exists() or path.read_bytes()!=data:path.write_bytes(data)
    return path
