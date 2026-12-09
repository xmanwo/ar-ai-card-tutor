"""Fetch pinned public data only. No user images or credentials are uploaded."""
from concurrent.futures import ThreadPoolExecutor, as_completed
import hashlib
import json
from pathlib import Path
import time
from urllib.parse import quote
import requests

ROOT=Path(__file__).resolve().parents[1]
COMMIT='538bc836fbd56693f3d73e2a7f17c9a85df07734'
REPO='Stormynova/Uno_Card_detection'
DEST=ROOT/'data/upstream_uno_extra'

def main():
    tree=json.loads((ROOT/'.debug/training_v2/upstream_tree.json').read_text())['tree']
    files=[x for x in tree if x['type']=='blob' and
        (x['path'].startswith(('UNO-DATASET--2/','UNO Dataset/'))) and
        (x['path'].endswith(('.jpg','.jpeg','.png','.yaml','README.md','README.dataset.txt','README.roboflow.txt')) or
         '/labels/' in x['path'] and x['path'].endswith('.txt')) and '/img/' not in x['path']]
    def fetch(item):
        path=DEST/item['path'];path.parent.mkdir(parents=True,exist_ok=True)
        url=f'https://raw.githubusercontent.com/{REPO}/{COMMIT}/'+quote(item['path'],safe='/')
        if not path.exists() or path.stat().st_size!=item['size']:
            for attempt in range(4):
                try:
                    response=requests.get(url,timeout=45);response.raise_for_status()
                    content=response.content
                    if len(content)!=item['size']:raise ValueError('Unexpected public file size')
                    # Check Git's blob digest against the pinned tree before accepting content.
                    if hashlib.sha1(f'blob {len(content)}\0'.encode()+content).hexdigest()!=item['sha']:raise ValueError('Git blob mismatch')
                    path.write_bytes(content);break
                except Exception:
                    if attempt==3:raise
                    time.sleep(attempt+1)
        return {'path':item['path'],'size':path.stat().st_size,'sha256':hashlib.sha256(path.read_bytes()).hexdigest()}
    entries=[]
    with ThreadPoolExecutor(max_workers=8) as pool:
        for future in as_completed([pool.submit(fetch,item) for item in files]):
            entries.append(future.result())
            if len(entries)%80==0:print(f'Fetched/verified {len(entries)}/{len(files)}',flush=True)
    (DEST/'download_manifest.json').write_text(json.dumps({'repository':f'https://github.com/{REPO}',
        'commit':COMMIT,'files':entries},indent=2),encoding='utf-8')
    print('Complete',len(entries),'files',sum(x['size'] for x in entries),'bytes',flush=True)

if __name__=='__main__':main()
