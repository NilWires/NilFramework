"""NilFramework bootloader: the real C core on a host Flash model, driven by the test's host client (the product client is the C# device tool).

No serial port and no board. The core is compiled for the host with the pinned
LLVM; without it the suite is skipped (hosted CI provides LLVM_BIN).
"""
import ctypes,json,os,subprocess,sys,tempfile,unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2];sys.path.insert(0,str(ROOT/'tooling'));sys.path.insert(0,str(Path(__file__).parent))
import booter_client as booter
import booter_client as loader
import device_booter
import device_profiles as profiles
from booter_client import elf

def llvm():
    for name in ['LLVM_BIN','NILFRAMEWORK_LLVM_BIN']:
        if os.environ.get(name) and (Path(os.environ[name])/'lld-link.exe').is_file():return Path(os.environ[name])
    tools=Path(os.environ.get('LOCALAPPDATA',''))/'NilFramework/tools.json'
    if tools.is_file():
        folder=json.loads(tools.read_text(encoding='utf-8')).get('llvm-bin')
        if folder and (Path(folder)/'lld-link.exe').is_file():return Path(folder)
    return None

EXPORTS=['model_reset','model_send','model_flash','model_counter','model_fail_write_at','model_app_valid','model_crc']
def compile_model(folder):
    tools=llvm();objects=[]
    for source in [ROOT/'platforms/stm32/booter/booter.c',Path(__file__).parent/'booter_host_port.c']:
        obj=folder/(source.stem+'.obj');objects.append(obj)
        subprocess.run([tools/'clang.exe','--target=x86_64-pc-windows-msvc','-std=c11','-O1','-ffreestanding','-fno-builtin','-Wall','-Wextra','-Werror','-I'+str(ROOT/'platforms/stm32/booter'),'-c',source,'-o',obj],check=True,capture_output=True)
    dll=folder/'booter.dll';subprocess.run([tools/'lld-link.exe','/dll','/noentry','/out:'+str(dll),*['/export:'+name for name in EXPORTS],*objects],check=True,capture_output=True)
    return dll

class Chip:
    """Stream over the modeled chip; `restarts` counts accepted start requests."""
    def __init__(self,library,fill=0xff):
        self.library=library;library.model_reset(fill);self.out=bytearray();self.restarts=0;self.corrupt_next=False
    def write(self,data):
        data=bytearray(data)
        if self.corrupt_next:data[len(data)//2]^=1;self.corrupt_next=False
        reply=ctypes.create_string_buffer(4096);count=ctypes.c_uint32()
        self.restarts+=self.library.model_send(bytes(data),len(data),reply,ctypes.byref(count));self.out+=reply.raw[:count.value]
    def read(self,count):
        data=bytes(self.out[:count]);del self.out[:count];return data
    def flush(self):pass
    def flash(self,address,count):
        return ctypes.string_at(self.library.model_flash()+address-loader.FLASH_BASE,count)

@unittest.skipUnless(llvm(),'LLVM with lld-link is required to compile the bootloader core for the host')
class BooterTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.folder=tempfile.mkdtemp(prefix='nf-booter-');cls.library=ctypes.CDLL(str(compile_model(Path(cls.folder))))
        cls.library.model_flash.restype=ctypes.c_void_p;cls.library.model_counter.restype=ctypes.c_uint32;cls.library.model_crc.restype=ctypes.c_uint32
        cls.profile=profiles.select('nucleo-g491re');cls.rows=booter.layout(cls.profile)
    def image(self,size=5000,gap=True):
        base=self.rows['appBase'];first=bytes((i*7+3)&255 for i in range(size))
        return elf([(base,first)]+([(base+size+3,b'data-after-a-gap')] if gap else []))
    def program(self,chip,image=None,build='build-0123abcd',**options):
        return booter.program(chip,image or self.image(),self.profile,build,**options)
    def test_crc_matches_the_host(self):
        for data in [b'',b'1',b'123456789',bytes(range(256))*5]:self.assertEqual(self.library.model_crc(data,len(data)),booter.crc32(data))
        self.assertEqual(booter.crc32(b'123456789'),0x0376e6e7)
    def test_blank_chip_reports_no_application(self):
        chip=Chip(self.library);found=booter.Client(chip).info()
        self.assertEqual((found['mode'],found['boardId'],found['revision'],found['chip'],found['appBase'],found['app'],found['buildId']),('booter','nucleo-g491re',self.profile['revision'],0x479,self.rows['appBase'],'none',''))
        self.assertEqual(booter.Client(chip).command('vNfRun'),'E03');self.assertEqual(chip.restarts,0)
    def test_load_writes_records_and_starts(self):
        chip=Chip(self.library,fill=0x00);seen=[];image=self.image();result=self.program(chip,image,progress=seen.append)
        runs,whole=booter.image_of(image,self.rows)
        self.assertEqual(chip.flash(self.rows['appBase'],len(whole)),whole)
        self.assertEqual((result['bytes'],result['verifiedByDevice'],result['started'],result['erasedPages'],chip.restarts),(len(whole),True,True,3,1))
        self.assertEqual(self.library.model_counter(1),0)  # No Flash word was programmed twice.
        self.assertTrue(self.library.model_app_valid());self.assertTrue(seen and seen[-1]==len(whole))
        found=booter.Client(chip).info();self.assertEqual((found['app'],found['buildId']),('valid','build-0123abcd'))
        # The bootloader's own pages keep their contents.
        self.assertEqual(chip.flash(loader.FLASH_BASE,self.rows['record']-loader.FLASH_BASE),bytes(self.rows['record']-loader.FLASH_BASE))
    def test_reload_forgets_the_old_application_first(self):
        chip=Chip(self.library);self.program(chip);client=booter.Client(chip)
        # A write over a recorded application is refused until it is erased.
        self.assertEqual(client.command(b'vFlashWrite:%x:'%self.rows['appBase']+bytes(8)),'E03')
        client.expect('vFlashErase:%x,%x'%(self.rows['appBase'],self.rows['pageBytes']),'Erase')
        self.assertFalse(self.library.model_app_valid());self.assertEqual(client.info()['app'],'none');self.assertEqual(client.command('vNfRun'),'E03')
        result=self.program(chip,self.image(size=9000),build='second');self.assertEqual((client.info()['buildId'],result['previousApp']),('second','none'))
    def test_damaged_application_is_not_started(self):
        chip=Chip(self.library);self.program(chip,run=False)
        ctypes.memset(self.library.model_flash()+self.rows['appBase']-loader.FLASH_BASE+100,0,1)
        self.assertFalse(self.library.model_app_valid());client=booter.Client(chip)
        self.assertEqual(client.info()['app'],'corrupt');self.assertEqual(client.command('vNfRun'),'E03');self.assertEqual(chip.restarts,0)
    def test_commit_checks_flash_not_the_host_claim(self):
        chip=Chip(self.library);client=booter.Client(chip);base=self.rows['appBase']
        client.expect('vFlashErase:%x,%x'%(base,self.rows['pageBytes']),'Erase');client.expect(b'vFlashWrite:%x:'%base+b'12345678','Write')
        self.assertEqual(client.command('vNfCommit:8,%x,build'%(booter.crc32(b'12345678')^1)),'E05');self.assertFalse(self.library.model_app_valid())
        self.assertEqual(client.command('qCRC:%x,8'%base),'C%08x'%booter.crc32(b'12345678'))
        client.expect('vNfCommit:8,%x,build'%booter.crc32(b'12345678'),'Commit');self.assertTrue(self.library.model_app_valid())
    def test_requests_outside_the_application_are_refused(self):
        chip=Chip(self.library,fill=0x00);client=booter.Client(chip);rows=self.rows;page=rows['pageBytes']
        for request in ['vFlashErase:%x,%x'%(loader.FLASH_BASE,page),'vFlashErase:%x,%x'%(rows['record'],page),'vFlashErase:%x,%x'%(rows['flashEnd']-page,2*page),'vFlashErase:%x,%x'%(rows['appBase']+8,page),'vFlashErase:%x,0'%rows['appBase'],'qCRC:%x,10'%loader.FLASH_BASE,'vNfCommit:%x,0,b'%(rows['flashEnd']-rows['appBase']+8),'vNfCommit:8,0,bad id']:
            self.assertRegex(client.command(request),'^E0[12]$',request)
        for request in [b'vFlashWrite:%x:'%rows['record']+bytes(8),b'vFlashWrite:%x:'%(rows['appBase']+4)+bytes(8),b'vFlashWrite:%x:'%rows['appBase']+bytes(7),b'vFlashWrite:%x:'%(rows['flashEnd']-8)+bytes(16)]:
            self.assertEqual(client.command(request),'E02')
        self.assertEqual(self.library.model_counter(0),0);self.assertEqual(client.command('vUnknown'),'')
    def test_binary_payload_and_damaged_packets(self):
        chip=Chip(self.library);client=booter.Client(chip);base=self.rows['appBase'];data=b'#$}*\x00\x7d\x23\x24'
        client.expect('vFlashErase:%x,%x'%(base,self.rows['pageBytes']),'Erase');client.expect(b'vFlashWrite:%x:'%base+data,'Write')
        self.assertEqual(chip.flash(base,8),data)
        chip.corrupt_next=True
        with self.assertRaisesRegex(booter.BooterError,'damaged packet'):client.command(b'vFlashWrite:%x:'%(base+8)+bytes(8))
        self.assertEqual(chip.flash(base+8,8),b'\xff'*8)
        chip.write(b'$'+b'A'*1200+b'#00');self.assertEqual(chip.read(10),b'-')  # Oversized: rejected, not overrun.
        self.assertEqual(client.info()['mode'],'booter')
    def test_another_board_or_layout_is_refused_before_erase(self):
        chip=Chip(self.library,fill=0x00);other={**self.profile,'id':'other-board'}
        with self.assertRaisesRegex(booter.BooterError,'nothing was erased'):booter.program(chip,self.image(),other,'b')
        with self.assertRaisesRegex(booter.BooterError,'nothing was erased'):booter.program(chip,self.image(),{**self.profile,'revision':'B'},'b')
        self.assertEqual(self.library.model_counter(0),0)
        # Firmware linked for a board without the bootloader does not fit the layout.
        with self.assertRaisesRegex(loader.LoaderError,'outside the device Flash'):booter.program(chip,elf([(loader.FLASH_BASE,b'12345678')]),self.profile,'b')
        with self.assertRaisesRegex(booter.BooterError,'not linked at the application base'):booter.program(chip,elf([(self.rows['appBase']+4096,b'12345678')]),self.profile,'b')
        self.assertEqual(self.library.model_counter(0),0)
    def test_failed_write_leaves_no_startable_application(self):
        chip=Chip(self.library);self.program(chip);self.library.model_fail_write_at(self.rows['appBase']+1024)
        with self.assertRaisesRegex(booter.BooterError,'Write at'):self.program(chip,build='new')
        self.assertFalse(self.library.model_app_valid());self.assertEqual(booter.Client(chip).command('vNfRun'),'E03')
    def test_layout_and_support(self):
        self.assertEqual((self.rows['appBase'],self.rows['record'],self.rows['flashEnd']),(0x08004000,0x08003800,0x08080000))
        self.assertFalse(device_booter.supported(profiles.select('nucleo-g071rb')));self.assertFalse(device_booter.supported(profiles.select('raspberry-pi-pico-2')))
        with self.assertRaisesRegex(booter.BooterError,'not available'):booter.layout(profiles.select('nucleo-g071rb'))

if __name__=='__main__':unittest.main()
