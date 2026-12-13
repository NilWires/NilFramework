"""GDB/MI2 parser and token-correlated subprocess transport (stdlib only)."""
import json
import queue
import re
import subprocess
import threading


def quote(value):
    return json.dumps(str(value),ensure_ascii=False)


class Parser:
    def __init__(self,text): self.text=text; self.pos=0
    def string(self):
        start=self.pos; self.pos+=1
        while self.pos<len(self.text):
            ch=self.text[self.pos]; self.pos+=1
            if ch=="\\": self.pos+=1
            elif ch=='"': break
        token=self.text[start:self.pos]
        # MI uses C escapes (including octal); decode without corrupting UTF-8.
        raw=token[1:-1]
        data=bytearray()
        for part in re.split(r'(\\(?:[0-7]{1,3}|.))',raw):
            if part.startswith('\\'):
                s=part[1:]
                if s[0].isdigit(): data.append(int(s,8)&255)
                else: data.extend({'n':'\n','r':'\r','t':'\t','b':'\b','f':'\f','v':'\v','a':'\a','"':'"',"'":"'",'\\':'\\'}.get(s,s).encode('utf-8'))
            else: data.extend(part.encode('utf-8'))
        return data.decode('utf-8','replace')
    def value(self):
        if self.text[self.pos]=='"': return self.string()
        opening=self.text[self.pos]; self.pos+=1
        end='}' if opening=='{' else ']'; values=[]
        while self.pos<len(self.text) and self.text[self.pos]!=end:
            match=re.match(r'([\w-]+)=',self.text[self.pos:])
            if match:
                key=match[1]; self.pos+=len(match[0]); values.append((key,self.value()))
            else: values.append(self.value())
            if self.pos<len(self.text) and self.text[self.pos]==',': self.pos+=1
        self.pos+=1
        if opening=='{': return dict(values)
        return values
    def results(self):
        result={}
        while self.pos<len(self.text):
            if self.text[self.pos]==',': self.pos+=1
            m=re.match(r'([\w-]+)=',self.text[self.pos:])
            if not m: break
            self.pos+=len(m[0]); result[m[1]]=self.value()
        return result


def parse(line):
    m=re.match(r'^(\d*)([\^*=+~@&])(.*)$',line)
    if not m: return None
    token,kind,rest=m.groups()
    if kind in '~@&': return (token,kind,Parser(rest).string())
    name,_,tail=rest.partition(',')
    return (token,kind,{'class':name,**Parser(tail).results()})


def items(value):
    """MI lists may contain bare tuples or repeated named results."""
    return [x[1] if isinstance(x,tuple) else x for x in value]


class Gdb:
    def __init__(self,executable,event,log=None):
        self.event=event; self.log=log; self.pending={}; self.serial=0; self.lock=threading.Lock(); self.closed=False
        self.process=subprocess.Popen([executable,'--nx','--quiet','--interpreter=mi2'],stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE,creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))
        threading.Thread(target=self._read,daemon=True).start()
        threading.Thread(target=self._stderr,daemon=True).start()
    def _stderr(self):
        for line in iter(self.process.stderr.readline,b''): self.event('output',{'category':'stderr','output':line.decode('utf-8','replace')})
    def _read(self):
        try:
            for raw in iter(self.process.stdout.readline,b''):
                line=raw.decode('utf-8','replace').rstrip('\r\n')
                if self.log: self.log('gdb',line)
                record=parse(line)
                if not record: continue
                token,kind,value=record
                if kind=='^':
                    with self.lock: waiter=self.pending.pop(token,None)
                    if waiter: waiter.put(value)
                elif kind=='*': self.event('exec',value)
                elif kind in '~@&': self.event('output',{'category':'stdout' if kind=='@' else 'console','output':value})
        finally:
            self.closed=True
            with self.lock:
                for waiter in self.pending.values(): waiter.put({'class':'error','msg':'GDB exited'})
                self.pending.clear()
            self.event('gdbExit',{'exitCode':self.process.wait()})
    def command(self,command,timeout=20):
        with self.lock:
            if self.closed: raise RuntimeError('GDB is closed')
            self.serial+=1; token=str(self.serial); waiter=queue.Queue(maxsize=1); self.pending[token]=waiter
            if self.log: self.log('mi',token+command)
            self.process.stdin.write((token+command+'\n').encode('utf-8')); self.process.stdin.flush()
        try: result=waiter.get(timeout=timeout)
        except queue.Empty:
            with self.lock: self.pending.pop(token,None)
            raise RuntimeError('GDB timeout: '+command.split()[0])
        if result['class']=='error': raise RuntimeError(result.get('msg','GDB error'))
        return result
    def close(self):
        if self.process.poll() is None:
            try: self.command('-gdb-exit',timeout=2)
            except (RuntimeError,OSError): pass
            try: self.process.wait(timeout=2)
            except subprocess.TimeoutExpired: self.process.kill(); self.process.wait()
