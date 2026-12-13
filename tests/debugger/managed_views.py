"""Synthetic ABI-5 memory, both pointer widths. No target execution or UI."""
import struct,sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[2]/'debugger'))
from views import Views

class Adapter:
 def __init__(self):self.refs={}
 def ref(self,value):
  key=len(self.refs)+1;self.refs[key]=value;return key

class Memory(Views):
 def __init__(self,bits):
  super().__init__(Adapter(),{'pointerBits':bits,'types':{}});self.data=bytearray(65536)
 def read(self,address,count):
  if not 0<address<=len(self.data)-count:raise RuntimeError('Invalid test address')
  return bytes(self.data[address:address+count])
 def put(self,address,value,size=None):self.data[address:address+(size or self.ptr)]=value.to_bytes(size or self.ptr,'little')
 def descriptor(self,address,size,kind=0,refs=0,offsets=0,stride=0):
  off=(12+self.ptr-1)//self.ptr*self.ptr
  for at,val in [(0,5),(4,size),(8,refs),(off+self.ptr,kind),(off+self.ptr+4,stride)]:self.put(address+at,val,4)
  self.put(address+off,offsets)
 def children(self,value,start=0,count=100):
  kind,data=self.a.refs[value['variablesReference']];return self.expand(kind,data,start,count)

for bits in [32,64]:
 v=Memory(bits);p=v.ptr
 # A managed class uses a generic DWARF pointer. Read members from ABI metadata,
 # not C++ casts or property getters. Both pointer widths must resolve fields.
 layout={'name':'Cell','size':p+4,'fields':[{'name':'Value','offset':p,'type':{'kind':'Int32'}}]}
 v.addresses[1000]=layout;v.descriptor(1000,p+4);v.put(24000,1000);v.put(24000+p,42,4)
 class Gdb:
  def command(self,command):
   assert 'cell' in command and 'Value' not in command,command
   return {'value':'0x5dc0'}
 v.a.gdb=Gdb();member=v.member('cell.Value',{'kind':'Reference'},0);assert member['value']=='42'
 try:v.member('cell.Missing',{'kind':'Reference'},0);raise AssertionError('Missing member accepted')
 except RuntimeError:pass
 assert v.member('cell',{'kind':'Reference'},0) is None
 # owner deliberately points elsewhere; address is always the first field.
 v.put(4096,8192);v.put(4096+p,12288);v.put(8192,1234,4)
 assert v.at('r',4096,{'kind':'ByRef','element':{'kind':'Int32'}})['value']=='ref 1234'
 v.put(4096,0);assert v.at('r',4096,{'kind':'ByRef','element':{'kind':'Int32'}})['variablesReference']==0
 # String header/payload, shared by exception fields.
 size=(p+8+p-1)//p*p;v.descriptor(1024,size,3);v.put(16384,1024);v.put(16384+p,4,4)
 v.data[16384+size:16384+size+8]='oops'.encode('utf-16-le')
 v.descriptor(1100,p*4+4+p+8);v.put(18000,1100);v.put(18000+p,16384);v.put(18000+p*3,16384);v.put(18000+p*4,12<<1,4)
 ex=v.reference('error',18000,{'kind':'Exception'});assert 'InvalidOperationException' in ex['value'] and 'oops' in ex['value']
 fields=v.children(ex);assert [x['name'] for x in fields]==['Message','InnerException','ParamName']
 assert fields[0]['value']=="'oops'" and fields[1]['value']=='null'
 assert len(v.children(ex,1,1))==1
 # Two invocations, first-registered first; no method is called.
 v.descriptor(1200,p*4+8,refs=2,offsets=1400);v.put(1400,p,4);v.put(1404,p*2,4)
 for address,previous,method in [(20000,0,0x1235),(21000,20000,0x4567)]:
  v.put(address,1200);v.put(address+p*2,previous);v.put(address+p*3,method);v.put(address+p*4,4,4);v.put(address+p*4+4,1,4)
 delegate=v.reference('callback',21000,{'kind':'Delegate'});assert delegate['value']=='Delegate[2]'
 invocations=v.children(delegate);assert len(invocations)==2
 assert v.children(invocations[0])[1]['value']=='0x1235'
 assert v.children(invocations[1])[1]['value']=='0x4567'
 v.put(20000+p*2,21000)
 try:v.reference('bad',21000,{'kind':'Delegate'})
 except RuntimeError:pass
 else:raise AssertionError('Delegate cycle accepted')
 v.put(20000+p*2,0);v.put(21000+p*4,5,4)
 try:v.reference('bad',21000,{'kind':'Delegate'})
 except RuntimeError:pass
 else:raise AssertionError('Invalid delegate arity accepted')
 # A failed optimized location must never retain expandable native children or
 # a stale memory address from the initial GDB var-object.
 class Unavailable:
  def command(self,text):raise RuntimeError('value has been optimized out')
 v.a.gdb=Unavailable()
 value=v.enrich({'name':'alias','value':'old','variablesReference':99,'memoryReference':'0x1000','indexedVariables':2,'namedVariables':1},{'kind':'ByRef','element':{'kind':'Int32'}},0,'alias')
 assert value['value'].startswith('<unavailable:') and value['variablesReference']==0
 assert not any(key in value for key in ['memoryReference','indexedVariables','namedVariables'])
 # New DWARF pointer metadata preserves the address after register promotion;
 # it requires no address-of expression and must not read the GC owner.
 value=v.enrich({'name':'alias','value':hex(8192),'type':'Int32 *','variablesReference':0},{'kind':'ByRef','element':{'kind':'Int32'}},0,'alias')
 assert value['value']=='ref 1234' and value['variablesReference']==0
print('PASS read-only byref/delegate/exception views, paging, corrupt chains (32/64 bit)')
