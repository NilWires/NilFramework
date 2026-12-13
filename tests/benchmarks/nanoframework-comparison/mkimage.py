"""Join .pe files into a nanoFramework deployment image: each padded to four bytes."""
import sys
out=b''
for p in sys.argv[2:]:
    b=open(p,'rb').read();out+=b+b'\0'*((-len(b))%4)
open(sys.argv[1],'wb').write(out);print(len(out))
