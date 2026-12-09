"""Extract labelled, real Quest 6/9 index crops from opt-in recognition captures.
The underline orientation CV supplies labels; ambiguous crops are skipped.
"""
import json,sys,cv2
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
PACKAGE=ROOT/'yolo/uno-recognition-2026-11-20'
sys.path.insert(0,str(PACKAGE))
from live_digit_orientation import read_index
CAPTURES=ROOT/'.debug/recognition_frames_candidate'
OUT=ROOT/'data/quest_digit_crops_v1'
counts={'6':0,'9':0}; skipped=0;seen=set()
for meta in sorted(CAPTURES.glob('hand_*.json')):
 try:data=json.loads(meta.read_text(encoding='utf-8'))
 except Exception:continue
 image_path=meta.with_suffix('.jpg')
 image=cv2.imread(str(image_path))
 if image is None:continue
 for i,d in enumerate(data.get('detections',[])):
  raw=d.get('raw_label','');parts=raw.rsplit('-',1)
  if len(parts)!=2 or parts[1] not in ('6','9') or not parts[0].startswith('l'):continue
  bbox=d.get('bbox_xyxy')
  if not bbox or min(bbox[2]-bbox[0],bbox[3]-bbox[1])<22:skipped+=1;continue
  answer=read_index(image,bbox)
  if answer not in (6,9):skipped+=1;continue
  x,y,r,b=map(int,bbox);margin=max(4,int(max(r-x,b-y)*.22));h,w=image.shape[:2]
  crop=image[max(0,y-margin):min(h,b+margin),max(0,x-margin):min(w,r+margin)]
  if crop.size==0:skipped+=1;continue
  # Deduplicate exact repeated capture metadata without discarding independent frames.
  key=(meta.name,i)
  if key in seen:continue
  seen.add(key);label=str(answer);folder=OUT/label;folder.mkdir(parents=True,exist_ok=True)
  name=f'{meta.stem}_det{i}_model{parts[1]}_cv{label}.jpg'
  cv2.imwrite(str(folder/name),crop,[cv2.IMWRITE_JPEG_QUALITY,96]);counts[label]+=1
print(json.dumps({'output':str(OUT),'counts':counts,'skipped_ambiguous_or_small':skipped},indent=2))
