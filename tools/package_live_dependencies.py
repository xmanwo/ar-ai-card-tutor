"""Package the local Windows runtime/data without Unity, secrets or a running service."""
import hashlib
import importlib.metadata
import json
import os
from pathlib import Path
import subprocess
import sys
import time
import zipfile

ROOT=Path(__file__).resolve().parents[1]
PACKAGE=ROOT/'yolo/uno-recognition-2026-11-20'

def files_below(folder):
    for directory,dirs,files in os.walk(folder):
        dirs[:]=sorted(d for d in dirs if d not in {'__pycache__','.git','.venv','.ultralytics','Ultralytics'})
        for name in sorted(files):
            if name.endswith(('.pyc','.pyo','.env')) or name.startswith('secrets'):continue
            yield Path(directory)/name

def main():
    target=ROOT/'dist/uno-live-dependencies-20261203.zip'
    target.parent.mkdir(exist_ok=True)
    if target.exists():raise SystemExit('Archive already exists; choose a fresh name before repackaging.')
    mapping={}
    def add(source,destination):mapping[destination.replace('\\','/')]=source
    for name in ('tools','docs','yolo','data'):
        for p in files_below(ROOT/name):
            rel=p.relative_to(ROOT)
            if name=='yolo' and (p.suffix=='.zip' or any(part in ('samples','snapshots') for part in rel.parts)):continue
            add(p,str(rel))
    for p in ROOT.glob('*.bat'):add(p,p.name)
    for name in ('README.md','LICENSE'):
        p=ROOT/name
        if p.is_file():add(p,name)
    base=Path(sys.base_prefix)
    for p in files_below(base):
        rel=p.relative_to(base)
        if rel.parts[0]=='Scripts' or rel.parts[:2]==('Lib','site-packages'):continue
        add(p,'runtime/python/'+rel.as_posix())
    for p in files_below(PACKAGE/'.venv/Lib/site-packages'):
        add(p,'runtime/python/Lib/site-packages/'+p.relative_to(PACKAGE/'.venv/Lib/site-packages').as_posix())
    commit=subprocess.check_output(['git','rev-parse','HEAD'],cwd=ROOT,text=True).strip()
    manifest={'git_commit':commit,'branch':'codex/live-20261203','python':sys.version,'platform':sys.platform,
        'packages':{d.metadata['Name']:d.version for d in importlib.metadata.distributions()},'files':[]}
    total=sum(p.stat().st_size for p in mapping.values());done=0;last=0
    print(f'Packaging {len(mapping)} files, {total/1e9:.2f} GB before compression',flush=True)
    partial=target.with_suffix('.zip.partial')
    with zipfile.ZipFile(partial,'w',compression=zipfile.ZIP_DEFLATED,compresslevel=1,allowZip64=True) as archive:
        for dest,source in sorted(mapping.items()):
            digest=hashlib.sha256();size=0
            with source.open('rb') as src,archive.open(dest,'w',force_zip64=True) as dst:
                while block:=src.read(4*1024*1024):digest.update(block);dst.write(block);size+=len(block)
            done+=size;manifest['files'].append({'path':dest,'bytes':size,'sha256':digest.hexdigest()})
            if time.monotonic()-last>25:
                print(f'{done/total:.0%} ({done/1e9:.2f}/{total/1e9:.2f} GB)',flush=True);last=time.monotonic()
        archive.writestr('MANIFEST.json',json.dumps(manifest,ensure_ascii=False,indent=2))
        archive.writestr('START_HERE.txt','1. Extract the entire ZIP.\n2. Run setup_local_runtime.bat.\n3. Run run_trained_hand_test.bat.\n4. Connect Quest and run connect_quest_usb.bat.\nSee docs/live_delivery_20261203.md. Unity and API keys are not included.\n')
    partial.rename(target)
    checksum=hashlib.file_digest(target.open('rb'),'sha256').hexdigest()
    target.with_suffix('.zip.sha256').write_text(checksum+'  '+target.name+'\n',encoding='utf-8')
    print(f'DONE: {target} ({target.stat().st_size/1e9:.2f} GB), SHA256 {checksum}',flush=True)

if __name__=='__main__':main()
