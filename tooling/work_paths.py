"""Where development scripts keep tools and build outputs when no path is given.

NILFRAMEWORK_WORK names the folder; without it the folder is `work` in the
NilFramework cache of the user. Tools are expected in `tools`, outputs go to
`builds`.
"""
import os
from pathlib import Path

WORK=Path(os.environ.get('NILFRAMEWORK_WORK') or Path(os.environ.get('NILFRAMEWORK_CACHE') or Path(os.environ.get('LOCALAPPDATA') or Path.home()/'.cache')/'NilFramework')/'work')
TOOLS=WORK/'tools'
BUILDS=WORK/'builds'
