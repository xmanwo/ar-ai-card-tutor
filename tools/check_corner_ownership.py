"""Deterministic card-ownership regressions using independently known render instances."""
import json
from collections import Counter
from pathlib import Path
import sys
import cv2
import numpy as np
from PIL import Image
import yaml
import prepare_uno_training as base

ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'yolo/uno-recognition-2026-11-20'))
from corner_pairing import pair_visible_corners

def render(name,angle,repeated=False):
    raw=cv2.cvtColor(np.array(Image.open(base.ART/(base.texture_key(name)+'.png')).convert('RGBA')),cv2.COLOR_RGBA2BGRA)
    texture=cv2.resize(raw,(240,360));glyphs=base.glyph_corners(texture,name)
    canvas=np.full((640,1000,3),(105,105,105),np.uint8);detections=[]
    for identity,centre in enumerate([(300,320),(700,320)] if repeated else [(500,320)]):
        matrix=cv2.getRotationMatrix2D((120,180),angle,1);matrix[:,2]+=np.array(centre)-np.array([120,180])
        warped=cv2.warpAffine(texture,matrix,(1000,640));alpha=warped[:,:,3:4]/255
        canvas=(canvas*(1-alpha)+warped[:,:,:3]*alpha).astype(np.uint8)
        for box,mask in glyphs:
            x1,y1,x2,y2=box;points=np.array([[x1,y1,1],[x2,y1,1],[x2,y2,1],[x1,y2,1]])@matrix.T
            lo=points.min(axis=0);hi=points.max(axis=0)
            detections.append({'raw':name,'pretty':name,'xyxy':tuple(np.r_[lo,hi].astype(int)),'conf':.9,'instance':identity})
    return canvas,detections

def main():
    cv2.setNumThreads(1);report={'cases':[]};folder=ROOT/'output/lowlight_training_20261202';folder.mkdir(parents=True,exist_ok=True)
    for name in ('lblue-5','lgreen-0','lyellow-7','lredskip-20','lcolor-40','lcolor-400'):
        for angle in (0,25,45,70,115,165):
            for repeated in (False,True):
                image,raw=render(name,angle,repeated)
                output=pair_visible_corners(image,raw)
                expected=2 if repeated else 1;actual=Counter(item['instance'] for item in output)
                false_merges=sum(i not in actual for i in range(expected));extra=sum(max(0,n-1) for n in actual.values())
                entry={'class':name,'angle':angle,'repeated':repeated,'expected':expected,'count':len(output),'false_merges':false_merges,'duplicate_instances':extra}
                report['cases'].append(entry)
                if len(output)!=expected:
                    for item in raw:
                        x1,y1,x2,y2=item['xyxy'];cv2.rectangle(image,(x1,y1),(x2,y2),(0,255,255),2)
                    cv2.imwrite(str(folder/f'pair_case_{name}_{angle}_{int(repeated)}.jpg'),image)
    report['false_merges']=sum(x['false_merges'] for x in report['cases'])
    report['duplicate_instances']=sum(x['duplicate_instances'] for x in report['cases'])
    report['exact_cases']=sum(x['count']==x['expected'] for x in report['cases'])
    # Identical adjacent cards in partially occluded fans must survive independently.
    name='lyellow-7';texture=cv2.cvtColor(cv2.resize(np.array(Image.open(base.ART/'Y7.png').convert('RGBA')),(240,360)),cv2.COLOR_RGBA2BGRA)
    glyph=base.glyph_corners(texture,name);rng=np.random.default_rng(202612055);dense=[]
    for i in range(12):
        image,rows,identities=base.synthetic_hand(rng,[texture],[glyph],with_instances=True);h,w=image.shape[:2];raw=[]
        for (_,x,y,bw,bh),identity in zip(rows,identities):
            raw.append({'raw':name,'pretty':name,'conf':.9,'instance':identity,
                'xyxy':(int((x-bw/2)*w),int((y-bh/2)*h),int((x+bw/2)*w),int((y+bh/2)*h))})
        actual=Counter(item['instance'] for item in pair_visible_corners(image,raw))
        dense.append({'case':i,'visible_cards':len(set(identities)),'false_merges':len(set(identities)-set(actual)),
            'duplicate_instances':sum(max(0,n-1) for n in actual.values())})
    report['dense_same_name_fans']=dense
    (folder/'corner_ownership.json').write_text(json.dumps(report,indent=2),encoding='utf-8')
    print({k:v for k,v in report.items() if k not in ('cases','dense_same_name_fans')},flush=True)
    print('Dense fans:',len(dense),'false merges:',sum(x['false_merges'] for x in dense),'remaining duplicates:',sum(x['duplicate_instances'] for x in dense),flush=True)
    if report['false_merges']:raise AssertionError('Distinct identical cards were merged')
    if any(x['false_merges'] for x in dense):raise AssertionError('An occluded adjacent identical card was swallowed')
    if report['exact_cases']<len(report['cases'])*.8:raise AssertionError('Too many full-card duplicates remain')

if __name__=='__main__':main()
