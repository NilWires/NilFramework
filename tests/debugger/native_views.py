"""Read-only native integer views use target, not Python-host, pointer width."""
import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[2]/'debugger'))
from views import Views
class MemoryViews(Views):
 def __init__(self,bits,data):super().__init__(None,{'pointerBits':bits,'types':{}});self.data=data
 def read(self,address,count):return self.data[address-4096:address-4096+count]
for bits in [32,64]:
 size=bits//8
 v=MemoryViews(bits,((1<<bits)-1).to_bytes(size,'little'))
 assert v.scalar('signed',4096,{'kind':'NativeInt'})['value']=='-1'
 assert v.scalar('unsigned',4096,{'kind':'NativeUInt'})['value']==str((1<<bits)-1)
 try:v.scalar('bad',4096,{'kind':'NativeUInt'},8 if size==4 else 4)
 except RuntimeError:pass
 else:raise AssertionError('Accepted incorrect target native integer width')
print('PASS native integer debugger views (32/64-bit unsigned, signed, invalid widths)')
