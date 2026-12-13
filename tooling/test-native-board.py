"""Native profile ownership, package/AF/DMA conflicts and deterministic SDK configuration."""
import argparse,copy,json,subprocess
from pathlib import Path
from board_profiles import REPO,ProfileError,generate,load,validate
from project_board import validated_directory
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True)
for name in ['llvm-bin','vendor-root','cmsis-core','libc-include']:p.add_argument('--'+name,type=Path)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO) or out.exists():p.error('Use a new external output directory')
out.mkdir(parents=True);raw=load(REPO/'boards/nucleo-g491re.json');checks=[]
def reject(name,change):
 value=copy.deepcopy(raw);change(value)
 try:validate(value)
 except ProfileError as error:checks.append({'case':name,'rejected':True,'reason':str(error)});return
 raise AssertionError(name+' was accepted')
reject('DMA channel collision',lambda v:v['i2c'][0]['dma'].update(rx='DMA1_Channel2'))
reject('same TX/RX channel',lambda v:v['spi'][0]['dma'].update(rx='DMA1_Channel3'))
reject('LED/SPI SCK collision',lambda v:v['spi'][0].update(sck='PA5'))
reject('invalid AF',lambda v:(v['exposed'].append('PA7'),v['spi'][0].update(miso='PA7')))
reject('unbonded pin',lambda v:v['exposed'].append('PD3'))
reject('reserved SWD',lambda v:(v['exposed'].append('PA13'),v['gpio'].append('PA13')))
reject('unexposed route',lambda v:v['exposed'].remove('PB3'))
reject('wrong public bus ID',lambda v:v['spi'][0].update(busId=0))
reject('out-of-range private slot',lambda v:v['spi'][0].update(slot=2))
reject('unknown DMA capability',lambda v:v['spi'][0]['dma'].update(tx='DMA1_Channel5'))
reject('unsupported I2C timing',lambda v:v['i2c'][0].update(frequencyHz=400000))
reject('unconfigured clock',lambda v:v['clock'].update(frequencyHz=170000000))
reject('invalid pin type',lambda v:v['gpio'].append(5))
reject('invalid package type',lambda v:v.update(package=[]))
reject('duplicate GPIO',lambda v:v['gpio'].append('PA5'))
reject('application facade',lambda v:v.update(Board={'Spi':{'Display':1}}))
folder=out/'generated';manifest=generate('nucleo-g491re',folder);before=(folder/'board.manifest.json').read_bytes();generate('nucleo-g491re',folder)
assert before==(folder/'board.manifest.json').read_bytes();identity=validated_directory(folder)
assert identity['platform']=='STM32' and not (folder/'Board.cs').exists() and not list(folder.glob('*.cs'))
assert 'NILFRAMEWORK_STM32_G4' in (folder/'Board.props').read_text()
for filename in ['board_config.c','board_config.h','board.cmake','Board.props','board.manifest.json']:
 path=folder/filename;original=path.read_bytes();path.write_bytes(original+b' ')
 # Whitespace at the end of a JSON manifest is legal; corrupt its hash instead.
 if filename=='board.manifest.json':
  data=json.loads(original);data['generatorSha256']='0'*64;path.write_text(json.dumps(data))
 try:
  try:validated_directory(folder)
  except (ProfileError,ValueError):pass
  else:raise AssertionError('Tampered generated file accepted: '+filename)
 finally:path.write_bytes(original)
assert validated_directory(folder)==identity
compiled=[]
if any([a.llvm_bin,a.vendor_root,a.cmsis_core,a.libc_include]):
 if not all([a.llvm_bin,a.vendor_root,a.cmsis_core,a.libc_include]):p.error('Supply all real-header tool paths together')
 lock=next(x for x in load(REPO/'tooling/stm32-family-lock.json')['families'] if x['family']=='G4')
 hal=a.vendor_root/lock['hal']['directory'];device=a.vendor_root/lock['device']['directory']
 for kind,root in [('hal',hal),('device',device)]:assert subprocess.check_output(['git','-C',str(root),'rev-parse','HEAD'],text=True).strip()==lock[kind]['commit']
 (folder/'stm32g4xx_hal_conf.h').write_bytes((hal/'Inc/stm32g4xx_hal_conf_template.h').read_bytes())
 for opt in ['0','2']:
  command=[a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m4','-mthumb','-std=c11','-ffreestanding','-Wall','-Wextra','-Werror','-O'+opt,'-DNILFRAMEWORK_STM32=1','-DNILFRAMEWORK_STM32_G4=1','-DSTM32G491xx']
  command+=['-I'+str(d) for d in [folder,a.libc_include,hal/'Inc',a.cmsis_core/'CMSIS/Core/Include',device/'Include',REPO/'framework/native']]
  command+=['-c',folder/'board_config.c','-o',folder/('board-'+opt+'.o')];r=subprocess.run(list(map(str,command)),capture_output=True,text=True);(out/('compile-'+opt+'.log')).write_text(r.stdout+r.stderr)
  assert r.returncode==0,r.stderr;compiled.append({'chip':'STM32G491xx','optimization':opt,'realHeaders':True})
(out/'report.json').write_text(json.dumps({'result':'pass','hardwareValidated':False,'nativeBspExecuted':False,'checks':checks,'objects':compiled,'identity':identity},indent=2)+'\n')
print('PASS',len(checks),'native profile refusals, deterministic generation, integrity and',len(compiled),'real-header objects')
