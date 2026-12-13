"""Bounded read-only ABI-5 views, driven by compiler type/variable metadata."""
import re
import struct
from mi import items,quote

class Views:
    def __init__(self,adapter,mapping):
        self.a=adapter; self.mapping=mapping; self.ptr=mapping.get('pointerBits',32)//8; self.addresses={int(address):mapping['types'][name] for name,address in mapping.get('typeAddresses',{}).items() if name in mapping.get('types',{})}
    def read(self,address,count):
        if count<0 or count>65536 or address<=0: raise RuntimeError('Invalid managed memory range')
        if not count: return b''
        result=self.a.gdb.command(f'-data-read-memory-bytes {hex(address)} {count}')
        data=b''.join(bytes.fromhex(x['contents']) for x in items(result.get('memory',[])))
        if len(data)!=count: raise RuntimeError('Incomplete memory read')
        return data
    def integer(self,address,size,signed=False): return int.from_bytes(self.read(address,size),'little',signed=signed)
    @staticmethod
    def address(value):
        m=re.match(r'^(0x[0-9a-fA-F]+|[0-9]+)(?:\s|$)',value)
        if not m: raise RuntimeError('Reference address is unavailable')
        return int(m[1],0)
    def layout(self,type_address):
        return self.addresses.get(type_address)
    def member(self,expression,hint,level):
        parts=expression.split('.')
        if len(parts)<2 or not hint or not all(re.fullmatch(r'[A-Za-z_]\w*',p) for p in parts):return None
        raw=self.a.gdb.command(f'-data-evaluate-expression --thread 1 --frame {level} '+quote(parts[0]))['value']
        value=self.enrich({'name':parts[0],'value':raw,'variablesReference':0},hint,level,parts[0])
        for name in parts[1:]:
            ref=value.get('variablesReference',0)
            if not ref:raise RuntimeError('Managed member is unavailable: '+name)
            kind,data=self.a.refs[ref]
            if kind!='managed-fields':raise RuntimeError('Only managed data fields can be evaluated; property getters are not executed')
            candidates=[v for v in self.expand(kind,data,0,100) if v['name']==name]
            if len(candidates)!=1:raise RuntimeError('Managed field is unavailable: '+name)
            value=candidates[0]
        return value
    def exception(self,address):
        if not address: return {'typeName':'Managed exception','message':'<no exception object>'}
        names=['Exception','SystemException','NullReferenceException','IndexOutOfRangeException','OutOfMemoryException','ArgumentException','ArgumentNullException','ArgumentOutOfRangeException','OverflowException','ArithmeticException','DivideByZeroException','InvalidOperationException','NotSupportedException','ApplicationException','FormatException','TypeInitializationException','InvalidCastException','NotImplementedException','TimeoutException']
        type_address=self.integer(address,self.ptr); layout=self.layout(type_address)
        flags=self.integer(address+self.ptr*4,4); kind=flags>>1
        name=layout['name'] if layout else 'System.'+names[kind-1] if 1<=kind<=len(names) else 'Managed exception'
        message=self.integer(address+self.ptr,self.ptr)
        text=self.reference('Message',message,{'kind':'String'})['value'] if message else '<default message; getter not executed>'
        return {'typeName':name,'fullTypeName':name,'message':text}
    def scalar(self,name,address,hint,size=None):
        kind=hint.get('kind','Int32'); size=size or (self.ptr if kind in ('NativeInt','NativeUInt') else 8 if kind in ('Int64','UInt64','Double') else 4)
        if kind in ('NativeInt','NativeUInt') and size!=self.ptr: raise RuntimeError('Debug native integer width does not match target pointer width')
        if kind in ('Single','Double') and size!=(4 if kind=='Single' else 8): raise RuntimeError('Debug scalar width does not match runtime storage')
        if kind in ('Single','Double'): value=str(struct.unpack('<f' if kind=='Single' else '<d',self.read(address,size))[0])
        else:
            n=self.integer(address,size,kind not in ('NativeUInt','UInt64','UInt32','UInt16','Byte','Char','Boolean')); value=('true' if n else 'false') if kind=='Boolean' else repr(chr(n)) if kind=='Char' and 0<=n<=65535 else str(n)
        return {'name':name,'value':value,'type':hint.get('name',kind),'variablesReference':0,'memoryReference':hex(address)}
    def at(self,name,address,hint,size=None):
        kind=hint.get('kind')
        if kind=='ValueType':
            layout=self.mapping.get('types',{}).get(hint.get('symbol'))
            if not layout: return {'name':name,'value':'<struct layout unavailable>','variablesReference':0}
            return {'name':name,'value':layout['name'],'type':layout['name'],'variablesReference':self.a.ref(('managed-fields',(address,layout))),'memoryReference':hex(address)}
        if kind in ('Reference','Array','String','ArrayBase','Boxed','Exception','Delegate','Null'):
            return self.reference(name,self.integer(address,self.ptr),hint)
        if kind=='ByRef':
            element=hint.get('element')
            if not element or element.get('kind')=='ByRef': raise RuntimeError('Invalid byref debug type')
            # HaByRef is {address, GC owner}; dereference the address, never the
            # owner. No target code or property getter is executed.
            target=self.integer(address,self.ptr)
            if not target: return {'name':name,'value':'ref <null address>','variablesReference':0}
            result=self.at(name,target,element); result['value']='ref '+result['value']; return result
        return self.scalar(name,address,hint,size)
    def reference(self,name,address,hint):
        v={'name':name,'value':'null' if address==0 else hex(address),'type':hint.get('name','Object'),'variablesReference':0}
        if address==0: return v
        v['memoryReference']=hex(address); type_address=self.integer(address,self.ptr)
        ref_offset=(12+self.ptr-1)//self.ptr*self.ptr; data=self.read(type_address,ref_offset+self.ptr+8)
        abi,size=struct.unpack_from('<II',data); kind,stride=struct.unpack_from('<II',data,ref_offset+self.ptr)
        if abi!=5 or size<self.ptr or size>65536: raise RuntimeError('Invalid runtime descriptor')
        if hint.get('kind')=='Delegate':
            nodes=[];seen=set();node=address; expected=self.ptr*4+8
            while node:
                if node in seen or len(nodes)>=32: raise RuntimeError('Invalid delegate invocation chain')
                seen.add(node)
                descriptor=self.integer(node,self.ptr)
                header=self.read(descriptor,ref_offset+self.ptr+8)
                node_abi,node_size,refs=struct.unpack_from('<III',header)
                node_kind=struct.unpack_from('<I',header,ref_offset+self.ptr)[0]
                offsets=self.integer(descriptor+ref_offset,self.ptr)
                if node_abi!=5 or node_size!=expected or refs!=2 or node_kind!=0 or not offsets:
                    raise RuntimeError('Invalid delegate descriptor')
                if self.integer(offsets,4)!=self.ptr or self.integer(offsets+4,4)!=self.ptr*2:
                    raise RuntimeError('Invalid delegate reference layout')
                arity=self.integer(node+self.ptr*4,4,True);is_static=self.integer(node+self.ptr*4+4,4,True)
                if not 0<=arity<=4 or is_static not in (0,1) or not self.integer(node+self.ptr*3,self.ptr) or (not is_static and not self.integer(node+self.ptr,self.ptr)): raise RuntimeError('Invalid delegate state')
                nodes.append(node);node=self.integer(node+self.ptr*2,self.ptr)
            nodes.reverse()
            v.update(value=f'Delegate[{len(nodes)}]',indexedVariables=len(nodes),variablesReference=self.a.ref(('managed-delegate-list',nodes)))
            return v
        if hint.get('kind')=='Exception':
            if size<self.ptr*4+4: raise RuntimeError('Invalid exception layout')
            details=self.exception(address)
            v.update(value=details['typeName']+' '+details['message'],type=details['typeName'],variablesReference=self.a.ref(('managed-exception',address)))
            return v
        if kind==3:
            count=self.integer(address+self.ptr,4,True)
            if not 0<=count<=1048576: raise RuntimeError('Invalid string length')
            text=self.read(address+size,min(count,256)*2).decode('utf-16-le','replace')
            v.update(value=repr(text)+(' …' if count>256 else ''),type='String'); return v
        if kind in (1,2,5):
            count=self.integer(address+self.ptr,4,True)
            if not 0<=count<=1048576 or not 0<stride<=65536: raise RuntimeError('Invalid array descriptor')
            element=hint.get('element')
            if not element:
                v['value']=f'Array[{count}] (element type unavailable)'; return v
            v.update(value=f'{element.get("name","?")}[{count}]',indexedVariables=count,variablesReference=self.a.ref(('managed-array',(address+size,count,stride,element)))); return v
        if kind==6:
            boxes={int(addr):self.mapping.get('boxes',{})[name] for name,addr in self.mapping.get('typeAddresses',{}).items() if name in self.mapping.get('boxes',{})}
            element=boxes.get(type_address)
            if element: v.update(value='boxed '+element['name'],variablesReference=self.a.ref(('managed-box',(address+stride,element)))); return v
        layout=self.layout(type_address)
        if layout:
            if layout['size']!=size: raise RuntimeError('Debug map and runtime object sizes disagree')
            v.update(value=layout['name']+' @ '+hex(address),type=layout['name'],variablesReference=self.a.ref(('managed-fields',(address,layout))))
        return v
    def enrich(self,variable,hint,level,expression):
        if not hint: return variable
        kind=hint.get('kind')

        try:
            if kind=='ByRef':
                # The compiler describes only the address component as a DWARF
                # pointer, independently of the GC owner. Pointer values remain
                # readable when the slot has been promoted into a register.
                # Old maps may describe the slot as Int32; retain their storage
                # path rather than interpreting a truncated integer as a pointer.
                if variable.get('type','').rstrip().endswith('*'):
                    element=hint.get('element')
                    if not element or element.get('kind')=='ByRef':raise RuntimeError('Invalid byref debug type')
                    target=self.address(variable['value'])
                    if not target:return {'name':variable['name'],'value':'ref <null address>','variablesReference':0}
                    result=self.at(variable['name'],target,element);result['value']='ref '+result['value'];return result
            if kind in ('ValueType','ByRef'):
                value=self.a.gdb.command(f'-data-evaluate-expression --thread 1 --frame {level} '+quote('(void*)&'+expression))['value']
                address=self.address(value)
                return self.at(variable['name'],address,hint)
            if kind in ('Reference','Array','String','ArrayBase','Boxed','Exception','Delegate','Null'): return self.reference(variable['name'],self.address(variable['value']),hint)
        except RuntimeError as error:
            variable['value']='<unavailable: '+str(error)+'>'
            # A native var-object may still advertise children when the managed
            # location was optimized into registers or no longer exists. Do not
            # expose those children as a valid managed object/struct snapshot.
            variable['variablesReference']=0
            for key in ('memoryReference','indexedVariables','namedVariables'):variable.pop(key,None)
        return variable
    def statics(self,context):
        # ABI-5 context prefix: five pointer/size_t fields, three u32, padding,
        # value_roots pointer, then statics linked list.
        offset=(self.ptr*5+12+self.ptr-1)//self.ptr*self.ptr+self.ptr
        node=self.integer(context+offset,self.ptr); seen=set(); result=[]
        types={int(addr):self.mapping['staticTypes'][name] for name,addr in self.mapping.get('typeAddresses',{}).items() if name in self.mapping.get('staticTypes',{})}
        while node:
            if node in seen or len(seen)>=256: raise RuntimeError('Invalid static storage chain')
            seen.add(node); descriptor=self.integer(node,self.ptr); layout=types.get(descriptor)
            if layout: result.append({'name':layout['name'],'value':f"state={self.integer(node+self.ptr*3,4)}",'variablesReference':self.a.ref(('managed-fields',(node,layout)))})
            node=self.integer(node+self.ptr,self.ptr)
        return result
    def expand(self,kind,data,start,count):
        if start<0 or count<0: raise RuntimeError('Invalid variable page')
        if kind=='managed-delegate-list':
            return [{'name':f'[{i}]','value':'Invocation','variablesReference':self.a.ref(('managed-delegate',data[i]))} for i in range(start,min(len(data),start+min(count or 100,100)))]
        if kind=='managed-delegate':
            result=[self.reference('Target',self.integer(data+self.ptr,self.ptr),{'kind':'Reference'}),
                    {'name':'Method','value':hex(self.integer(data+self.ptr*3,self.ptr)),'variablesReference':0},
                    self.scalar('Arity',data+self.ptr*4,{'kind':'Int32'}),
                    self.scalar('IsStatic',data+self.ptr*4+4,{'kind':'Boolean'})]
            return result[start:start+min(count or 100,100)]
        if kind=='managed-exception':
            result=[self.reference(name,self.integer(data+self.ptr*i,self.ptr),{'kind':kind}) for name,i,kind in [('Message',1,'String'),('InnerException',2,'Exception'),('ParamName',3,'String')]]
            return result[start:start+min(count or 100,100)]
        if kind=='managed-box':
            return [self.at('Value',data[0],data[1])] if start==0 else []
        if kind=='managed-statics': return data[start:start+min(count or 100,100)]
        if kind=='managed-array':
            address,length,stride,element=data; end=min(length,start+(count or 100),start+100)
            return [self.at(f'[{i}]',address+i*stride,element,stride) for i in range(start,end)]
        address,layout=data; result=[]
        for field in layout['fields'][start:start+min(count or 100,100)]:
            offset=field['offset']
            if offset<0 or offset>=layout['size']: raise RuntimeError('Invalid debug field offset')
            name=field['name']; match=re.fullmatch(r'<(.+)>k__BackingField',name); name=match[1] if match else name
            result.append(self.at(name,address+offset,field['type']))
        return result
