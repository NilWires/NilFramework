"""NilFramework DAP over GDB/MI. stdin/stdout are exclusively DAP framed JSON."""
import base64
import collections
import hashlib
import json
from pathlib import Path
import queue
import re
import subprocess
import sys
import threading
from mi import Gdb,items,quote
from views import Views

def drain(stream):
    # Reads a child's stderr line by line until EOF, so a child that writes a lot never blocks on a full
    # pipe. The last lines are kept for the message of a failed start; the thread is returned so that
    # the caller can wait for the end of the output of a child that has exited.
    lines=collections.deque(maxlen=200)
    def read():
        for line in iter(stream.readline,b''): lines.append(line)
    thread=threading.Thread(target=read,daemon=True); thread.start()
    return lines,thread
def drained(lines,thread):
    thread.join(timeout=2)
    return b''.join(lines).decode('utf-8','replace')[-2000:]

class Adapter:
    def __init__(self):
        self.seq=0; self.write_lock=threading.Lock(); self.close_lock=threading.RLock(); self.log_lock=threading.Lock(); self.gdb=None; self.model=None
        self.stopped=False; self.configured=False; self.started=False; self.ended=False; self.closing=False; self.run_to_entry=False
        self.usb=False; self.usb_step=False; self.usb_last_bp=None; self.usb_disabled=[]
        self.exception_breakpoints=[]; self.exception_stop=False; self.frame_lines={}; self.mapping={}; self.views=None; self.frame_symbols={}; self.names={}; self.breakpoints={}; self.frames={}; self.refs={}; self.next_ref=1; self.varobjects=[]; self.log_file=None
    def send(self,message):
        with self.write_lock:
            self.seq+=1; message={'seq':self.seq,**message}; data=json.dumps(message,ensure_ascii=False).encode('utf-8')
            sys.stdout.buffer.write(f'Content-Length: {len(data)}\r\n\r\n'.encode()+data); sys.stdout.buffer.flush()
    def event(self,name,body=None): self.send({'type':'event','event':name,'body':body or {}})
    def log(self,direction,value):
        with self.log_lock:
            if self.log_file: self.log_file.write(json.dumps({'direction':direction,'value':value},ensure_ascii=False)+'\n'); self.log_file.flush()
    def gdb_event(self,name,value):
        if name=='output': self.event('output',value)
        elif name=='exec':
            if value['class']=='running':
                self.stopped=False; self.exception_stop=False; self.frames.clear(); self.refs.clear(); self.event('continued',{'threadId':1,'allThreadsContinued':True})
            elif value['class']=='stopped':
                if not self.started: return
                self.stopped=True; self.frames.clear(); self.frame_symbols.clear(); self.refs.clear()
                reason=value.get('reason','pause')
                self.usb_last_bp=value.get('bkptno') if reason=='breakpoint-hit' else None
                if reason.startswith('exited'): self.finish(); return
                mapped='breakpoint' if reason=='breakpoint-hit' else 'step' if reason in ('end-stepping-range','function-finished','location-reached') else 'pause'
                if self.usb_step and mapped!='breakpoint': mapped='step'
                self.usb_step=False
                self.exception_stop=value.get('bkptno') in self.exception_breakpoints
                if self.exception_stop: mapped='exception'
                body={'reason':mapped,'threadId':1,'allThreadsStopped':True}
                if value.get('bkptno','').isdigit(): body['hitBreakpointIds']=[int(value['bkptno'])]
                if value.get('signal-name'): body['description']=value.get('signal-meaning',value['signal-name'])
                if self.usb_disabled:
                    disabled=self.usb_disabled;self.usb_disabled=[]
                    gdb=self.gdb
                    def restore_and_stop():
                        if self.closing:return
                        try:gdb.command('-break-enable '+' '.join(disabled))
                        except RuntimeError as error:self.event('output',{'category':'stderr','output':str(error)+'\n'})
                        if not self.closing:self.event('stopped',body)
                    threading.Thread(target=restore_and_stop,daemon=True).start()
                else:self.event('stopped',body)
        elif name=='gdbExit' and not self.closing:
            self.finish(); threading.Thread(target=self.close,daemon=True).start()
    def finish(self):
        if not self.ended: self.ended=True; self.event('terminated')
    def ref(self,value):
        n=self.next_ref; self.next_ref+=1; self.refs[n]=value; return n
    def stopped_only(self):
        if not self.gdb or not self.stopped or self.ended: raise RuntimeError('Target is not stopped')
    def cleanup_vars(self):
        for name in self.varobjects:
            try: self.gdb.command('-var-delete '+name)
            except RuntimeError: pass
        self.varobjects.clear(); self.refs.clear(); self.frames.clear()
    def close(self):
        with self.close_lock:
            if self.closing: return
            self.closing=True
            if self.gdb:
                # A probe keeps the CPU halted when the session ends at a stop, and the board then looks dead
                # (its firmware answers nothing). Let the program run on before the debugger leaves.
                strategy=getattr(self,'reset_strategy',None)
                if strategy and getattr(self,'stopped',False):
                    try: self.gdb.command('-interpreter-exec console '+quote('monitor '+('resume' if strategy=='openocd' else 'go')),timeout=3)
                    except (RuntimeError,OSError): pass
                self.gdb.close(); self.gdb=None
            if self.model:
                if self.model.poll() is None: self.model.terminate()
                try: self.model.wait(timeout=3)
                except subprocess.TimeoutExpired: self.model.kill(); self.model.wait()
                self.model=None
            with self.log_lock:
                if self.log_file: self.log_file.close(); self.log_file=None
            self.finish()
    def launch(self,args):
        if self.started: raise RuntimeError('A target is already launched')
        program=Path(args['program']).resolve()
        if not program.is_file(): raise RuntimeError('ELF program does not exist: '+str(program))
        header=program.read_bytes()[:20]
        if len(header)<20 or header[:4]!=b'\x7fELF' or header[5]!=1: raise RuntimeError('Expected a little-endian ELF program')
        machine=int.from_bytes(header[18:20],'little')
        self.exception_registers=('$a1','$a2') if machine==243 else ('$r1','$r2')
        debug_map=Path(args.get('debugMap',program.with_suffix('.nilframework.json')))
        if args.get('debugMap') and not debug_map.is_file(): raise RuntimeError('Debug map does not exist: '+str(debug_map))
        if debug_map.is_file():
            mapping=json.loads(debug_map.read_text(encoding='utf-8-sig'))
            if mapping.get('schemaVersion')!=1: raise RuntimeError('Unsupported NilFramework debug map version')
            if mapping.get('elfSha256') and mapping['elfSha256']!=hashlib.sha256(program.read_bytes()).hexdigest(): raise RuntimeError('Debug map does not match ELF SHA256')
            self.mapping=mapping; self.names=mapping['methods']
            if not isinstance(self.names,dict) or not all(isinstance(k,str) and isinstance(v,str) for k,v in self.names.items()): raise RuntimeError('Invalid method map')
        target=args.get('target')
        agent_model=args.get('usbAgentModel',False)
        if agent_model and (not args.get('model') or target or args.get('usbPort')):
            raise RuntimeError('usbAgentModel requires model=true without hardware target/usbPort')
        if args.get('usbPort'):
            if args.get('model') or target: raise RuntimeError('USB mode cannot also select a model/remote target')
            if not self.mapping.get('usbDebug') or not self.mapping.get('elfSha256') or not self.mapping.get('usbPoints'): raise RuntimeError('USB debug requires an ELF-bound USB Debug map')
            self.usb=True
            bridge_args=[sys.executable,str(Path(__file__).with_name('usb_bridge.py')),'--port',str(args['usbPort'])]
            if args.get('miLog'):bridge_args+=['--log',str(Path(args['miLog']).with_suffix('.usb.jsonl'))]
            self.model=subprocess.Popen(bridge_args,stdout=subprocess.PIPE,stderr=subprocess.PIPE,creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))
            self.model_errors=drain(self.model.stderr)
            result=queue.Queue();stream=self.model.stdout;threading.Thread(target=lambda:result.put(stream.readline()),daemon=True).start()
            try:line=result.get(timeout=8)
            except queue.Empty:raise RuntimeError('USB bridge startup timed out')
            if not line:raise RuntimeError('USB bridge failed: '+drained(*self.model_errors))
            target='127.0.0.1:'+str(json.loads(line)['port'])
        if args.get('model',False):
            llvm=args.get('llvmBin')
            if not llvm: raise RuntimeError('Model launch requires llvmBin')
            if agent_model:
                if not self.mapping.get('usbDebug') or not self.mapping.get('elfSha256') or not self.mapping.get('usbPoints'):
                    raise RuntimeError('USB agent model requires an ELF-bound USB Debug map')
                self.usb=True
                command=[sys.executable,str(Path(__file__).with_name('usb_agent_model.py')),'--program',str(program),'--llvm-bin',llvm,'--entry',args.get('entry','debug_start')]
            else:
                command=[sys.executable,str(Path(__file__).with_name('model.py')),'--program',str(program),'--llvm-bin',llvm,'--entry',args.get('entry','ha_entry'),'--arguments',*[str(int(x)) for x in args.get('modelArguments',[7,5])]]
            self.model=subprocess.Popen(command,stdout=subprocess.PIPE,stderr=subprocess.PIPE,creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))
            self.model_errors=drain(self.model.stderr)
            result=queue.Queue(); stream=self.model.stdout; threading.Thread(target=lambda:result.put(stream.readline()),daemon=True).start()
            try: line=result.get(timeout=8)
            except queue.Empty: raise RuntimeError('Model startup timed out')
            if not line: raise RuntimeError('Model startup failed: '+drained(*self.model_errors))
            target='127.0.0.1:'+str(json.loads(line)['port'])
        if not target or not re.fullmatch(r'[A-Za-z0-9_.-]+:[0-9]{1,5}',target): raise RuntimeError('Supply explicit host:port target, or model=true. No automatic hardware connection.')
        if args.get('miLog'):
            self.log_file=open(args['miLog'],'w',encoding='utf-8')
        self.gdb=Gdb(args.get('gdbPath','arm-none-eabi-gdb'),self.gdb_event,self.log)
        for command in ['-gdb-set pagination off','-gdb-set confirm off','-gdb-set mi-async on','-gdb-set print elements 100','-gdb-set print repeats 10']:
            self.gdb.command(command)
        self.gdb.command('-file-exec-and-symbols '+quote(program))
        # A Debug image calls the debug agent at every C# source point. With a hardware probe the
        # agent is idle, and Step Into must pass over it instead of stopping inside its code.
        self.gdb.command('-interpreter-exec console '+quote('skip -rfunction ^ha_usb_'))
        # DWARF uses C++ as a carrier for C# names, but managed `this` is an
        # opaque reference. C++ implicit-member lookup breaks even sizeof or
        # &local in instance frames. The adapter exposes C-like expressions.
        if self.mapping:self.gdb.command('-gdb-set language c')
        for before,after in args.get('sourceFileMap',{}).items():
            self.gdb.command('-interpreter-exec console '+quote('set substitute-path '+quote(before)+' '+quote(after)))
        self.gdb.command('-target-select remote '+target)
        reset_strategy=args.get('resetStrategy')
        if reset_strategy:
            if args.get('model') or self.usb or reset_strategy not in ['openocd','jlink']:raise RuntimeError('Reset strategy is only valid for explicit hardware debugger launches')
            commands=['reset halt'] if reset_strategy=='openocd' else ['reset','halt']
            for command in commands:self.gdb.command('-interpreter-exec console '+quote('monitor '+command))
        self.reset_strategy=reset_strategy
        self.run_to_entry=bool(args.get('runToEntry'))
        if self.run_to_entry and (args.get('model') or self.usb):raise RuntimeError('Hardware entry run is not available in this transport')
        if self.usb:
            if not self.mapping.get('usbFlashChecks'):raise RuntimeError('USB map lacks firmware verification ranges')
            for check in self.mapping['usbFlashChecks']:
                digest=hashlib.sha256()
                for offset in range(0,check['size'],16384):
                    size=min(16384,check['size']-offset)
                    data=self.gdb.command(f"-data-read-memory-bytes {hex(check['address']+offset)} {size}").get('memory',[])
                    raw=b''.join(bytes.fromhex(row['contents']) for row in items(data))
                    if len(raw)!=size:raise RuntimeError('Incomplete USB firmware verification read')
                    digest.update(raw)
                if digest.hexdigest()!=check['sha256']:raise RuntimeError('USB target firmware does not match selected ELF; upload the Debug build first')
        if self.mapping:
            width=int(self.gdb.command('-data-evaluate-expression '+quote('sizeof(void*)'))['value'])*8
            if width!=self.mapping.get('pointerBits'): raise RuntimeError('Debug map pointer width does not match GDB target')
            if self.mapping.get('elfSha256'): self.views=Views(self,self.mapping)
        self.started=True; self.stopped=True; self.stop_on_entry=args.get('stopOnEntry',True)
        self.event('initialized')
        if reset_strategy:self.event('capabilities',{'capabilities':{'supportsRestartRequest':True}})
        return {}
    def frame(self,number):
        if number not in self.frames: raise RuntimeError('Stale or unknown stack frame; refresh stackTrace')
        return self.frames[number]
    def hint(self,symbol,name,level):
        line=self.frame_lines.get(level,0)
        candidates=[s for s in self.mapping.get('scopedVariables',{}).get(symbol,[]) if s['name']==name and s['startLine']<=line<=s['endLine']]
        if candidates: return min(candidates,key=lambda s:s['endLine']-s['startLine'])['type']
        return self.mapping.get('variables',{}).get(symbol,{}).get(name)
    def variable(self,value):
        children=int(value.get('numchild','0')); name=value['name']
        return {'name':value.get('exp',name),'value':value.get('value','<unavailable>'),'type':value.get('type',''),'variablesReference':self.ref(('var',name)) if children else 0,'evaluateName':value.get('exp',name)}
    def request(self,command,a):
        if command=='initialize':
            if a.get('linesStartAt1',True) is False or a.get('columnsStartAt1',True) is False or a.get('pathFormat','path')!='path': raise RuntimeError('This adapter requires 1-based lines/columns and filesystem paths')
            return {'supportsConfigurationDoneRequest':True,'supportsEvaluateForHovers':True,'supportsTerminateRequest':True,'supportsReadMemoryRequest':True,'supportsDelayedStackTraceLoading':True,'supportsConditionalBreakpoints':True,'supportsSteppingGranularity':True,'supportsExceptionInfoRequest':True,'exceptionBreakpointFilters':[{'filter':'all','label':'All managed throws (first chance)','default':False},{'filter':'uncaught','label':'Exceptions escaping managed native entry','default':False}]}
        if command=='launch':
            try: return self.launch(a)
            except Exception:
                self.close(); raise
        if command in ('disconnect','terminate'): self.close(); return {}
        if command=='restart':
            if not self.started or self.ended or not getattr(self,'reset_strategy',None):raise RuntimeError('Restart requires a connected SWD/JTAG hardware session')
            if not self.stopped:
                self.gdb.command('-exec-interrupt')
                import time
                deadline=time.monotonic()+5
                while not self.stopped and time.monotonic()<deadline:time.sleep(.01)
                self.stopped_only()
            commands=['reset halt'] if self.reset_strategy=='openocd' else ['reset','halt']
            for text in commands:self.gdb.command('-interpreter-exec console '+quote('monitor '+text))
            self.cleanup_vars();self.gdb.command('-break-insert -t ha_entry');self.gdb.command('-exec-continue')
            return {}
        if command=='setExceptionBreakpoints':
            self.stopped_only(); filters=a.get('filters',[])
            if self.usb and filters: raise RuntimeError('USB safe-point debugging does not break on native exception markers; use C# source breakpoints')
            if a.get('filterOptions') or any(f not in ('all','uncaught') for f in filters): raise RuntimeError('Unsupported exception filter')
            if self.exception_breakpoints: self.gdb.command('-break-delete '+' '.join(self.exception_breakpoints))
            self.exception_breakpoints=[]
            if filters:
                phase=self.exception_registers[1]
                condition=f'({phase} == 1 || {phase} == 2)' if len(set(filters))==2 else phase+' == '+('1' if 'all' in filters else '2')
                bp=self.gdb.command('-break-insert -c '+quote(condition)+' '+quote('*ha_debug_exception'))['bkpt']
                self.exception_breakpoints=[bp['number']]
            return {'breakpoints':[{'verified':True} for f in filters]}
        if command=='exceptionInfo':
            self.stopped_only()
            if not self.exception_stop: raise RuntimeError('Not stopped on a managed exception')
            pointer=Views.address(self.gdb.command('-data-evaluate-expression '+quote(self.exception_registers[0]))['value'])
            phase=int(self.gdb.command('-data-evaluate-expression '+quote(self.exception_registers[1]))['value'],0)
            details=self.views.exception(pointer) if self.views else {'typeName':'Managed exception','message':hex(pointer)}
            return {'exceptionId':details['typeName'],'description':details['message'],'breakMode':'always' if phase==1 else 'unhandled','details':details}
        if command=='configurationDone':
            if not self.started or self.ended: raise RuntimeError('No launched target')
            if self.configured: raise RuntimeError('Target already configured')
            self.configured=True
            if self.run_to_entry:
                self.gdb.command('-break-insert -t ha_entry');self.cleanup_vars();self.gdb.command('-exec-continue');return {}
            if not self.stop_on_entry: self.cleanup_vars(); self.gdb.command('-exec-continue')
            else: self.event('stopped',{'reason':'entry','threadId':1,'allThreadsStopped':True})
            return {}
        if command=='threads': return {'threads':[{'id':1,'name':'NilFramework core 0'}]} if self.started and not self.ended else {'threads':[]}
        if command=='pause':
            if not self.gdb or not self.started or self.ended: raise RuntimeError('No launched target')
            self.gdb.command('-exec-interrupt'); return {}
        self.stopped_only()
        if command=='setBreakpoints':
            path=str(Path(a['source']['path']).resolve()); old=self.breakpoints.get(path,[])
            if old: self.gdb.command('-break-delete '+' '.join(old))
            result=[]; keep=[]
            for bp in a.get('breakpoints',[]):
                try:
                    condition=' -c '+quote(self.expression(bp['condition'])) if bp.get('condition') else ''
                    if self.usb:
                        points=[p for p in self.mapping['usbPoints'] if Path(p['file']).resolve()==Path(path) and p['line']>=int(bp['line'])]
                        if not points:raise RuntimeError('No instrumented USB point at/after requested source line; rebuild C with native debug markers')
                        chosen=min(points,key=lambda p:(p['line'],p['address']))
                        location=' '+quote('*'+hex(chosen['address']))
                    else:location=' --source '+quote(path)+' --line '+str(int(bp['line']))
                    value=self.gdb.command('-break-insert'+condition+location)['bkpt']
                    keep.append(value['number']); result.append({'id':int(value['number']),'verified':value.get('addr') not in (None,'<PENDING>'),'line':chosen['line'] if self.usb else int(value.get('line',bp['line'])),'source':{'name':Path(path).name,'path':path}})
                except RuntimeError as error: result.append({'verified':False,'line':bp['line'],'message':str(error)})
            self.breakpoints[path]=keep; return {'breakpoints':result}
        if command=='stackTrace':
            low=int(a.get('startFrame',0)); count=min(int(a.get('levels',100)) or 100,100); high=low+count-1
            rows=items(self.gdb.command(f'-stack-list-frames {low} {high}').get('stack',[])); frames=[]
            for row in rows:
                level=int(row['level']); fid=self.ref(('frame',level)); self.frames[fid]=level; self.frame_symbols[fid]=row.get('func'); self.frame_lines[level]=int(row.get('line',0))
                f={'id':fid,'name':self.names.get(row.get('func'),row.get('func','<unknown>')),'line':int(row.get('line',0)),'column':1,'instructionPointerReference':row.get('addr','0x0')}
                if row.get('fullname') or row.get('file'): f['source']={'name':Path(row.get('file','')).name,'path':row.get('fullname',row.get('file'))}
                frames.append(f)
            return {'stackFrames':frames}
        if command=='scopes':
            level=self.frame(a['frameId']); symbol=self.frame_symbols.get(a['frameId'])
            scopes=[{'name':'Arguments and locals','variablesReference':self.ref(('scope',(level,symbol))),'expensive':False}]
            context_name=self.mapping.get('contextVariables',{}).get(symbol)
            if self.views and context_name:
                try:
                    value=self.gdb.command(f'-data-evaluate-expression --thread 1 --frame {level} '+quote(context_name))['value']
                    snapshot=self.views.statics(Views.address(value))
                except RuntimeError as error: snapshot=[{'name':'<unavailable>','value':str(error),'variablesReference':0}]
                scopes.append({'name':'Statics (initialized storage)','variablesReference':self.ref(('managed-statics',snapshot)),'expensive':False})
            return {'scopes':scopes}
        if command=='variables':
            kind,value=self.refs.get(a['variablesReference'],(None,None))
            if kind=='scope':
                level,symbol=value
                rows=self.gdb.command(f'-stack-list-variables --thread 1 --frame {level} --all-values').get('variables',[]); variables=[]
                for row in items(rows):
                    if row['name']==self.mapping.get('contextVariables',{}).get(symbol): continue
                    try:
                        v=self.gdb.command(f'-var-create --thread 1 --frame {level} - * '+quote(row['name'])); self.varobjects.append(v['name']); v['exp']=row['name']; variable=self.variable(v)
                        hint=self.hint(symbol,row['name'],level)
                        variables.append(self.views.enrich(variable,hint,level,row['name']) if self.views else variable)
                    except RuntimeError: variables.append({'name':row['name'],'value':row.get('value','<optimized out>'),'variablesReference':0})
            elif kind and kind.startswith('managed-'):
                return {'variables':self.views.expand(kind,value,int(a.get('start',0)),int(a.get('count',0)))}
            elif kind=='var': variables=[self.variable(v) for v in items(self.gdb.command('-var-list-children --all-values '+value).get('children',[]))]
            else: raise RuntimeError('Stale or unknown variablesReference; refresh scopes')
            start=int(a.get('start',0)); count=int(a.get('count',0)); return {'variables':variables[start:start+count] if count else variables[start:]}
        if command=='evaluate':
            expression=self.expression(a['expression']); level=self.frame(a['frameId']) if 'frameId' in a else 0
            symbol=self.frame_symbols.get(a.get('frameId'))
            member=self.views.member(expression,self.hint(symbol,expression.split('.')[0],level),level) if self.views else None
            if member:return {'result':member['value'],'type':member.get('type',''),'variablesReference':member['variablesReference'],**({'memoryReference':member['memoryReference']} if 'memoryReference' in member else {})}
            value=self.gdb.command(f'-var-create --thread 1 --frame {level} - * '+quote(expression)); self.varobjects.append(value['name']); v=self.variable(value)
            symbol=self.frame_symbols.get(a.get('frameId')); hint=self.hint(symbol,expression,level)
            if self.views: v=self.views.enrich(v,hint,level,expression)
            return {'result':v['value'],'type':v['type'],'variablesReference':v['variablesReference']}
        if command=='readMemory':
            address=int(a['memoryReference'],0)+int(a.get('offset',0)); count=int(a['count'])
            if address<0 or not 0<=count<=65536: raise RuntimeError('Invalid memory range (max 64 KiB)')
            if count==0: return {'address':hex(address),'data':''}
            data=self.gdb.command(f'-data-read-memory-bytes {hex(address)} {count}').get('memory',[])
            contents=b''.join(bytes.fromhex(row['contents']) for row in items(data)); return {'address':hex(address),'data':base64.b64encode(contents).decode()}
        if command in ('continue','next','stepIn','stepOut'):
            self.cleanup_vars(); mi={'continue':'-exec-continue','next':'-exec-next','stepIn':'-exec-step','stepOut':'-exec-finish'}[command]
            if self.usb and command!='continue':
                if a.get('granularity')=='instruction':raise RuntimeError('USB debugging steps instrumented C#/C points, not individual CPU instructions')
                if command=='stepOut':
                    parents=items(self.gdb.command('-stack-list-frames 1 30').get('stack',[]))
                    known=set(self.names)|set(self.mapping.get('nativeMethods',[]))
                    if not any(f.get('func') in known for f in parents):raise RuntimeError('USB stepOut requires an instrumented C# or C caller')
                if self.usb_last_bp:
                    self.gdb.command('-break-disable '+self.usb_last_bp);self.usb_disabled.append(self.usb_last_bp);self.usb_last_bp=None
                monitor={'next':'ha-next','stepIn':'ha-step','stepOut':'ha-finish'}[command]
                self.gdb.command('-interpreter-exec console '+quote('monitor '+monitor));self.usb_step=True;mi='-exec-continue'
            if a.get('granularity')=='instruction' and command in ('next','stepIn'): mi+='-instruction'
            self.gdb.command(mi); return {'allThreadsContinued':True} if command=='continue' else {}
        raise RuntimeError('Unsupported DAP request: '+command)
    @staticmethod
    def assigns(text):
        # '=' may only appear inside ==, !=, <= and >=. Shift assignments are
        # rejected first: '<<=' and '>>=' otherwise look like a comparison.
        return bool(re.search(r'<<=|>>=',text)) or '=' in re.sub(r'==|!=|<=|>=','',text)
    @staticmethod
    def expression(text):
        # Read-only C-like DWARF expressions; no calls, assignment, CLI or C# execution.
        if '\n' in text or '\r' in text or len(text)>1024 or not re.fullmatch(r'[\w\s.\[\]+*/%&|^~!<>=()-]+',text,re.ASCII) or re.search(r'\w\s*\(|[)\]]\s*\(|\b(?:new|delete|throw)\b|\+\+|--|->|/\*|//',text) or Adapter.assigns(text): raise RuntimeError('Only read-only numeric/local/member/index expressions are supported; no C# evaluator or calls')
        return text
    def run(self):
        try:
            while True:
                headers={}
                while True:
                    line=sys.stdin.buffer.readline()
                    if not line: return
                    if line in (b'\r\n',b'\n'): break
                    key,value=line.decode('ascii').split(':',1); headers[key.lower()]=value.strip()
                size=int(headers['content-length'])
                if not 0<size<=8*1024*1024: raise ValueError('Invalid DAP Content-Length')
                data=sys.stdin.buffer.read(size)
                if len(data)!=size: return
                request=json.loads(data)
                if not isinstance(request,dict): raise ValueError('DAP payload must be an object')
                if request.get('type')!='request': continue
                response={'type':'response','request_seq':request['seq'],'command':request['command'],'success':True}
                try: response['body']=self.request(request['command'],request.get('arguments',{}))
                except (RuntimeError,ValueError,KeyError,TypeError,IndexError,OSError) as error: response.update(success=False,message=str(error))
                self.send(response)
        finally: self.close()

if __name__=='__main__': Adapter().run()
