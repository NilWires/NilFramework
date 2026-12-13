"""Explicit purchased-board fixtures. SDK routes are never inferred from a board name."""
import hashlib,json,re
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
def profiles():
 rows=json.loads((ROOT/'boards/peripherals/catalog.json').read_text(encoding='utf-8'))['boards']
 from board_source import hardware
 if rows['nucleo-g491re']!={'source':'boards/nucleo-g491re.json'}:raise ValueError('G491 catalog must reference the unified board source')
 rows['nucleo-g491re']=hardware()
 return rows
def pin(value):
 if not re.fullmatch(r'P[A-K](?:[0-9]|1[0-5])',value):raise ValueError('Invalid MCU pin '+str(value))
 return (ord(value[1])-65)*16+int(value[2:])
def validate(row):
 if row['platform'] not in ['STM32','ESP32']:raise ValueError('Unsupported platform')
 claims=[*row['gpio'],*row['spi']['pins'],*row['i2c']['pins'],row['adc']['pin'],row['pwm']['pin'],*row['uart']['pins']]
 if len(claims)!=len(set(claims)):raise ValueError('Conflicting fixture pins')
 if set(claims)&set(row['reserved']):raise ValueError('Fixture uses reserved board pins')
 for p in claims:
  if row['platform']=='STM32':pin(p)
  elif type(p)!=int or not 0<=p<=23:raise ValueError('Invalid C6 application GPIO')
 channels=row['spi']['dma']+row['i2c']['dma']
 if len(channels)!=len(set(channels)):raise ValueError('DMA resource conflict')
 if row['platform']=='ESP32':
  if row['spi']['instance']!='SPI2' or row['spi']['busId']!=1 or row['i2c']['busId']!=1 or row['uart']['instance']!='UART1':raise ValueError('C6 fixture reserves flash SPI and uses nanoFramework public bus IDs 1/1')
  if row['adc']['pin']!=row['adc']['channel'] or not 0<=row['adc']['channel']<=6:raise ValueError('Invalid C6 ADC1 route')
 return row
def selected(name):return validate(profiles()[name])
def render(name,out):
 p=selected(name);out.mkdir(parents=True,exist_ok=True)
 if p['platform']=='ESP32':
  from peripheral_esp32 import render as backend
 else:
  from peripheral_stm32 import render as backend
 files=backend(p)
 for key,value in files.items():(out/key).write_text(value,encoding='utf-8')
 manifest={'board':name,'profile':p,'files':{k:hashlib.sha256(v.encode()).hexdigest() for k,v in files.items()},'hardwareValidated':False}
 (out/'profile.json').write_text(json.dumps(manifest,indent=2)+'\n',encoding='utf-8')
 return p
