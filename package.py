from pathlib import Path
from zipfile import ZipFile,ZIP_DEFLATED
root=Path(__file__).parent
base=['NaiwaPet.exe','NaiwaPet.exe.config','奶蛙-Windows-完整使用手册.md']
with ZipFile(root/'NaiwaPet.zip','w',ZIP_DEFLATED) as z:
 for name in base:z.write(root/name,name)
with ZipFile(root/'奶蛙-Windows-成品与源码.zip','w',ZIP_DEFLATED) as z:
 for name in base:z.write(root/name,'NaiwaPetWindows/'+name)
 for p in sorted((root/'Source').rglob('*')):
  if p.is_file():z.write(p,'NaiwaPetWindows/'+p.relative_to(root).as_posix())
print('Release packages created; no private data included.')
