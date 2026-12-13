import re,sys,statistics
def load(p):
    d={}
    for line in open(p):
        m=re.search(r'test=(\S+) ns=(\d+) count=(\d+)',line)
        if m:d.setdefault(m[1],[]).append((int(m[2]),int(m[3])))
        elif 'FAILED' in line:print('FAILED',line.strip())
    return d
nf=load(sys.argv[1]);nil=load(sys.argv[2])
print('test | nF median ns (min-max) n | NilF median ns (min-max) n | ratio')
for t in nf:
    a=[x[0] for x in nf[t]];b=[x[0] for x in nil.get(t,[])]
    ma=statistics.median(a);mb=statistics.median(b) if b else 0
    print(f'{t} | {ma:.0f} ({min(a)}-{max(a)}) n={len(a)} | {mb:.0f} ({min(b)}-{max(b)}) n={len(b)} | {ma/mb:.1f}x' if b else t)
