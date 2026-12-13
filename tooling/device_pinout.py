"""Validation of connector maps. The pinout report is a command of the C# device tool."""
import re

SIGNALS={'VDD','E5V','BOOT0','GND','AGND','NC','IOREF','NRST','3V3','5V','VIN','VBAT','VREFP','5V_USB_CHGR'}

def validate_pinout(profile):
    p=profile['pinout']
    if set(p)!={'format','boardRevision','orientation','sources','notes','headers'} or p['format']!=1:raise ValueError('Invalid pinout schema')
    def text(s):
        if not isinstance(s,str) or len(s)>2048 or any(ord(c)<32 for c in s):raise ValueError('Invalid pinout text')
    text(p['boardRevision']);text(p['orientation'])
    if not isinstance(p['sources'],list) or not p['sources']:raise ValueError('Pinout needs provenance')
    for source in p['sources']:
        if set(source)!={'title','url'} or not re.fullmatch(r'https://[^\s<>"\x00-\x1f]+',source['url']):raise ValueError('Invalid pinout source')
        text(source['title'])
    if not isinstance(p['notes'],dict):raise ValueError('Invalid pinout notes')
    for key,value in p['notes'].items():text(key);text(value)
    if not isinstance(p['headers'],list) or not 1<=len(p['headers'])<=32:raise ValueError('Invalid headers')
    ids=set()
    for h in p['headers']:
        if set(h)-{'labels'}!={'id','description','columns','reverse','signals'}:raise ValueError('Invalid header schema')
        if not re.fullmatch(r'[A-Z][A-Z0-9]{0,15}',h['id']) or h['id'] in ids:raise ValueError('Duplicate/invalid connector')
        ids.add(h['id']);text(h['description'])
        if type(h['columns'])!=int or h['columns'] not in (1,2) or type(h['reverse'])!=bool:raise ValueError('Invalid connector layout')
        if not isinstance(h['signals'],list) or not 1<=len(h['signals'])<=128 or len(h['signals'])%h['columns']:raise ValueError('Invalid connector contacts')
        for signal in h['signals']:
            if not isinstance(signal,str) or not all(x in SIGNALS or re.fullmatch(r'P[A-K](?:[0-9]|1[0-5])',x) for x in signal.split('/')):raise ValueError('Invalid connector signal')
        if 'labels' in h:
            if not isinstance(h['labels'],list) or len(h['labels'])!=len(h['signals']):raise ValueError('Header label count mismatch')
            for label in h['labels']:text(label)
    if profile['id']=='nucleo-g491re':
        if {h['id']:len(h['signals']) for h in p['headers']}!={'CN7':38,'CN10':38,'CN5':10,'CN6':8,'CN8':6,'CN9':8}:raise ValueError('Incomplete NUCLEO connector map')
        from board_source import ROOT
        import json
        ports=json.loads((ROOT/'boards/chips/stm32g491re.json').read_text())['packages']['LQFP64']['ports']
        for h in p['headers']:
            for signal in h['signals']:
                for pin in signal.split('/'):
                    if pin.startswith('P') and re.fullmatch(r'P[A-K][0-9]+',pin) and not ports.get(pin[1],0)&(1<<int(pin[2:])):raise ValueError('Unbonded connector GPIO')
    return p
