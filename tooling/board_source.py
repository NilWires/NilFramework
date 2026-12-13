"""One editable G491 board source; consumers derive their own data-only views."""
import copy,json
from pathlib import Path

ROOT=Path(__file__).resolve().parents[1]
SOURCE=ROOT/'boards/nucleo-g491re.json'

def profile():
    return json.loads(SOURCE.read_text(encoding='utf-8'))

def hardware():
    return profile()['hardware']

def native_view(source):
    """Compatibility projection for the older C-only BSP generator."""
    h=source['hardware'];s=h['spi'];i=h['i2c']
    exposed=list(dict.fromkeys(h['gpio']+s['pins']+i['pins']))
    return {'schemaVersion':2,'id':source['id'],'kind':'board',
        'description':'NUCLEO-G491RE MB1367: derived from the unified device profile',
        'platform':source['platform'],'chip':'STM32'+source['chip'],'package':'LQFP64',
        'clock':{'source':'HSI16','frequencyHz':h['clockHz']},'exposed':exposed,
        'reserved':{p:'Reserved by the unified board profile' for p in h['reserved']},
        'gpio':copy.deepcopy(h['gpio']),
        'spi':[dict(instance=s['instance'],busId=s['busId'],slot=0,sck=s['pins'][0],mosi=s['pins'][1],miso=s['pins'][2],dma=dict(zip(['tx','rx'],s['dma'])))],
        'i2c':[dict(instance=i['instance'],busId=i['busId'],slot=0,sda=i['pins'][0],scl=i['pins'][1],frequencyHz=100000,dma=dict(zip(['tx','rx'],i['dma'])))],
        'timeoutMs':1000}
