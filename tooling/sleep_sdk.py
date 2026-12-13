"""Pinned real ESP-IDF sleep declarations and explicit C6 CPU-model config."""
from pathlib import Path
def prepare(out,idf,libc,host=False):
 out=Path(out);out.mkdir(parents=True,exist_ok=True);idf=Path(idf)
 (out/'sdkconfig.h').write_text('#define CONFIG_IDF_TARGET_ESP32C6 1\n',encoding='ascii')
 paths=[out,*[idf/('components/'+s) for s in ['esp_hw_support/include','esp_common/include','hal/include','hal/esp32c6/include','soc/esp32c6/include','soc/include']]]
 return [*['-I'+str(p) for p in paths],'-isystem',str(libc),*(['-D__STDC__=1'] if host else [])]
