"""Build the explicit pinned portable TLS archive; no upstream targets or downloads."""
import argparse
from pathlib import Path
from bearssl_tls import archive
p=argparse.ArgumentParser(description=__doc__)
p.add_argument('--root',dest='bearssl',type=Path,required=True);p.add_argument('--output',type=Path,required=True);p.add_argument('--llvm-bin',type=Path,required=True);p.add_argument('--architecture',choices=['host','arm'],required=True)
a=p.parse_args();print(archive(a,a.output,a.architecture)[0])
