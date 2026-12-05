from pathlib import Path
from zipfile import ZipFile
import hashlib, json, xml.etree.ElementTree as ET
root=Path(__file__).resolve().parent.parent
manifest=json.loads((root/'checks/文件清单.json').read_text(encoding='utf-8'))
for item in manifest:
 p=root/item['path']
 assert p.is_file(),str(p)
 assert p.stat().st_size==item['bytes'],str(p)
 assert hashlib.sha256(p.read_bytes()).hexdigest()==item['sha256'],str(p)
 if p.suffix.lower()=='.zip':
  with ZipFile(p) as z:assert z.testzip() is None,str(p)
for folder,project,version in [('CalendarPlanner','CalendarPlanner','1.8.7'),('weather','Weather','1.3.1'),('OneSaying','OneSaying','1.4.0')]:
 base=root/'source'/folder
 assert ET.parse(base/(project+'.csproj')).find('.//Version').text==version
 data=json.loads((base/'plugin.json').read_text(encoding='utf-8'))
 assert data['dll']==project+'.dll'
 if 'version' in data:assert data['version']==version
for p in (root/'release').glob('*.zip'):
 if '-source-' in p.name:continue
 assert p.stat().st_size<15000000
 with ZipFile(p) as z:
  dlls=[n for n in z.namelist() if n.endswith('.dll')]
  assert len(dlls)==1,str(p)
  assert len(z.read(dlls[0]))<5000000
print(f'PASS: {len(manifest)} files; hashes, archive CRCs, versions and installation sizes verified')
