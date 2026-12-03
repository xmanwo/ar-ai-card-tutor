"""Extend v1 without moving its held-out scenes into training; write a separate v2 dataset."""
import hashlib
import json
import os
from collections import Counter
from pathlib import Path
import cv2
import numpy as np
from PIL import Image
import yaml
import prepare_uno_training as base

ROOT=Path(__file__).resolve().parents[1]
DEST=ROOT/'data/uno_hand_lowlight_v2'
OLD=ROOT/'data/uno_hand_v1'
EXTRA=ROOT/'data/upstream_uno_extra/UNO-DATASET--2'

def darken(image,rng):
    h,w=image.shape[:2];small=rng.uniform(.25,1.0,(3,3)).astype(np.float32)
    shade=cv2.resize(small,(w,h),interpolation=cv2.INTER_CUBIC)
    shade=np.clip(shade,.25,1)
    gain=float(rng.uniform(.28,.65));gamma=float(rng.uniform(1.05,1.6))
    linear=(image.astype(np.float32)/255)**gamma
    result=linear*255*gain*shade[:,:,None]
    result+=rng.normal(0,float(rng.uniform(1.2,5)),result.shape)
    if rng.random()<.30:result=cv2.GaussianBlur(result,(3,3),float(rng.uniform(.3,.7)))
    return np.clip(result,0,255).astype(np.uint8)

def dhash(image):
    gray=cv2.resize(cv2.cvtColor(image,cv2.COLOR_BGR2GRAY),(17,16))
    return int.from_bytes(np.packbits(gray[:,1:]>gray[:,:-1]).tobytes(),'big')

def link(source,target):
    if not target.exists():
        try:os.link(source,target)
        except OSError:
            import shutil
            shutil.copy2(source,target)

def main():
    cv2.setNumThreads(1)
    if (DEST/'manifest.json').exists():print('Already prepared',DEST);return
    config=yaml.safe_load((OLD/'data.yaml').read_text());classes=config['names'];lookup={c:i for i,c in enumerate(classes)}
    for split in ('train','val','test'):
        for kind in ('images','labels'):(DEST/split/kind).mkdir(parents=True,exist_ok=True)
    hashes=[];splits={};samples=[];counts=Counter();rejected=Counter()
    for split in ('train','val','test'):
        for path in sorted((OLD/split/'images').iterdir()):
            label=OLD/split/'labels'/(path.stem+'.txt')
            link(path,DEST/split/'images'/path.name);link(label,DEST/split/'labels'/label.name)
            counts['v1_'+split]+=1
            if path.stem.startswith('real_'):
                digest=hashlib.sha256(path.read_bytes()).hexdigest();splits[digest]=split;hashes.append(dhash(cv2.imread(str(path))))
    # This upstream stores a single corner as pixel xyxy on a stretched 640x640 image,
    # not normalized YOLO. Crop around that corner to avoid treating the unlabelled
    # second corner as a negative. Never derive ground truth from our own model.
    extra_hashes=[]
    for category in ('dark_bg','non-plain_bg','plain_bg','tilted'):
        metadata=EXTRA/category/'data.yaml'
        if not metadata.exists():metadata=EXTRA/'dark_bg/data.yaml'
        names=yaml.safe_load(metadata.read_text())['names']
        for path in sorted((EXTRA/category/'images').glob('*.jpg')):
            label=EXTRA/category/'labels'/(path.stem+'.txt')
            if not label.exists():rejected['missing_annotation']+=1;continue
            lines=label.read_text().splitlines()
            if len(lines)!=1 or len(lines[0].split())!=5:rejected['malformed_or_missing_box']+=1;continue
            values=list(map(float,lines[0].split()));cls=int(values[0]);x1,y1,x2,y2=values[1:]
            if values[0]!=cls or cls>=len(names) or names[cls] not in lookup or not 0<=x1<x2<=640 or not 0<=y1<y2<=640:
                rejected['invalid_box_or_class']+=1;continue
            image=cv2.imread(str(path))
            if image is None or min(image.shape[:2])<200:rejected['invalid_image']+=1;continue
            digest=hashlib.sha256(path.read_bytes()).hexdigest();signature=dhash(image)
            if digest in splits:rejected['exact_duplicate_scene']+=1;continue
            if any((signature^v).bit_count()<=12 for v in hashes+extra_hashes):rejected['near_duplicate_scene']+=1;continue
            extra_hashes.append(signature)
            # Keep all views from an original photo in one split.
            bucket=int(hashlib.sha256(path.stem.encode()).hexdigest()[:8],16)%100
            split='train' if bucket<75 else 'val' if bucket<88 else 'test'
            image=cv2.resize(image,(640,640),interpolation=cv2.INTER_AREA)
            pad=max(x2-x1,y2-y1)*.65
            l=max(0,int(x1-pad));t=max(0,int(y1-pad));r=min(640,int(x2+pad));b=min(640,int(y2+pad))
            rows=[(lookup[names[cls]],((x1+x2)/2-l)/(r-l),((y1+y2)/2-t)/(b-t),(x2-x1)/(r-l),(y2-y1)/(b-t))]
            name=f'extra_{category}_{path.stem}';base.write_sample(DEST,split,name,image[t:b,l:r],rows)
            samples.append({'source':str(path.relative_to(ROOT)),'sha256':digest,'split':split,'category':category,'name':name})
            counts[f'extra_{category}_{split}']+=1
    print('Extra real data:',dict(counts), 'rejected',dict(rejected),flush=True)
    textures=[cv2.cvtColor(cv2.resize(np.array(Image.open(base.ART/(base.texture_key(name)+'.png')).convert('RGBA')),(240,360)),cv2.COLOR_RGBA2BGRA) for name in classes]
    glyphs=[base.glyph_corners(texture,name) for texture,name in zip(textures,classes)]
    # Independent seeds for generated train, validation and test fans. Real v1 splits remain intact.
    for split,seed,total in [('train',20261202,1200),('val',20261203,80),('test',20261204,120)]:
        rng=np.random.default_rng(seed)
        for i in range(total):
            image,rows=base.synthetic_hand(rng,textures,glyphs)
            if not rows:continue
            lowlight=i%3!=0
            if lowlight:image=darken(image,rng)
            base.write_sample(DEST,split,f'fan2_{"dark" if lowlight else "normal"}_{i:05d}',image,rows)
            counts[f'fan_{split}']+=1
            if i%200==0:print('Synthetic',split,i,'/',total,flush=True)
    for split in ('train','val','test'):
        rng=np.random.default_rng({'train':20261301,'val':20261302,'test':20261303}[split])
        images=sorted((OLD/split/'images').glob('real_*'))
        if split=='train':images=images[::3]
        elif split=='val':images=images[::2]
        for i,path in enumerate(images):
            rows=base.read_labels(OLD/split/'labels'/(path.stem+'.txt'))
            base.write_sample(DEST,split,'dark_'+path.stem,darken(cv2.imread(str(path)),rng),rows)
            counts['dark_augmentation_'+split]+=1
    config['path']=str(DEST);(DEST/'data.yaml').write_text(yaml.safe_dump(config,sort_keys=False),encoding='utf-8')
    manifest={'seed':20261202,'base_dataset':'uno_hand_v1','counts':dict(counts),'rejected':dict(rejected),'extra_real_samples':samples,
        'sources':{'extra_real':'https://github.com/Stormynova/Uno_Card_detection/tree/538bc836fbd56693f3d73e2a7f17c9a85df07734/UNO-DATASET--2',
                   'extra_real_license':'CC BY 4.0, as declared in folder data.yaml','synthetic_card_art':'CC0; see Unity UnoCards/Source.json'},
        'excluded_sources':{'UNO Dataset':'14 non-color classes, incompatible with deployed 54 classes'},
        'annotation_conversion':'Single corner pixel xyxy on 640x640 -> normalized YOLO on corner crop; broken class-only rows excluded.',
        'split_policy':'Preserve v1 splits; near-duplicate scenes excluded globally; all derivatives stay with their source; synthetic split seeds differ.',
        'test_conditions':'Dark test derivatives and synthetic fans are controlled stress tests, not independent real Quest ground truth.',
        'user_images_used_in_training':False,'split_counts':{s:len(list((DEST/s/'images').iterdir())) for s in ('train','val','test')}}
    (DEST/'manifest.json').write_text(json.dumps(manifest,indent=2),encoding='utf-8')
    print('Dataset complete:',manifest['split_counts'],flush=True)

if __name__=='__main__':main()
