"""Frozen baseline/candidate comparison on held-out original, dark and fan conditions."""
from collections import Counter
import argparse
import gc
import hashlib
import json
from pathlib import Path
import statistics
import sys
import time
import train_uno_hand

ROOT=Path(__file__).resolve().parents[1]
PACKAGE=ROOT/'yolo/uno-recognition-2026-11-20'
DATA=ROOT/'data/uno_hand_lowlight_v2'
OUT=ROOT/'output/lowlight_training_20261202'

def canonical(value):return value.casefold().replace('draw two','draw 2')

def main():
    global OUT
    parser=argparse.ArgumentParser()
    parser.add_argument('--candidate',default=str(PACKAGE/'models/best_hand_lowlight_20261202.pt'))
    parser.add_argument('--output',default=str(OUT))
    args=parser.parse_args();OUT=Path(args.output).resolve()
    import cv2
    import torch
    import yaml
    from ultralytics import YOLO,settings
    sys.path.insert(0,str(PACKAGE));import detect_v2 as detector
    settings.update({key:False for key in ('sync','hub','wandb','mlflow','clearml','comet','neptune','tensorboard','raytune','dvc') if key in settings})
    torch.set_num_threads(2);cv2.setNumThreads(1);OUT.mkdir(parents=True,exist_ok=True)
    config=yaml.safe_load((DATA/'data.yaml').read_text());sets={}
    for tag,pattern in [('normal','real_*'),('lowlight','dark_real_*'),('fan','fan2_*'),('extra_real','extra_*')]:
        paths=sorted((DATA/'test/images').glob(pattern));listing=OUT/f'{tag}_test.txt';listing.write_text('\n'.join(str(p.resolve()) for p in paths)+'\n')
        cfg={**config,'test':str(listing.resolve())};p=OUT/f'{tag}_test.yaml';p.write_text(yaml.safe_dump(cfg,sort_keys=False));sets[tag]=(p,len(paths))
    report={'test_sets':{k:v[1] for k,v in sets.items()},'models':{},'warnings':[
        'Dark derivatives and generated fans are controlled stress tests, not independent real Quest test scenes.',
        'Original pretrained model training history is unknown. Original public-test scores alone do not prove generalization.',
        'Phone metric compares label multisets on one user photograph; it is not localization mAP or a real headset accuracy claim.'],
        'test_images_used_for_training_or_checkpoint_selection':False}
    phone=cv2.imread(str(ROOT/'.debug/recognition_eval/hand8_phone.jpg'))
    expected=Counter(canonical(x) for x in json.loads((ROOT/'output/recognition_trial/hand8_results.json').read_text())['expected'])
    for tag,path in [('current',PACKAGE/'models/best_hand_candidate_20261121.pt'),('candidate',Path(args.candidate))]:
        model=YOLO(str(path));entry={'path':str(path),'sha256':hashlib.sha256(path.read_bytes()).hexdigest(),'conditions':{}}
        for condition,(config,n) in sets.items():
            if not n:continue
            metrics=model.val(data=str(config),split='test',imgsz=640,batch=8,workers=0,device=0,
                plots=False,save_json=False,verbose=False,project=str(OUT/'validation'),name=tag+'_'+condition,exist_ok=True)
            entry['conditions'][condition]={'images':n,'precision':float(metrics.box.mp),'recall':float(metrics.box.mr),
                'map50':float(metrics.box.map50),'map50_95':float(metrics.box.map),'inference_ms':float(metrics.speed['inference'])}
            print(tag,condition,entry['conditions'][condition],flush=True)
        detector.detect_multiscale(model,phone,device='0');times=[]
        for _ in range(5):
            torch.cuda.synchronize();start=time.perf_counter();detections=detector.detect_multiscale(model,phone,device='0');torch.cuda.synchronize();times.append((time.perf_counter()-start)*1000)
        actual=Counter(canonical(x['pretty']) for x in detections)
        entry['phone']={'matched':sum((actual&expected).values()),'expected':sum(expected.values()),'count':len(detections),
            'missing':list((expected-actual).elements()),'extra':list((actual-expected).elements()),'median_warm_ms':statistics.median(times),'detections':detections}
        preview=phone.copy()
        for item in detections:
            x1,y1,x2,y2=item['xyxy'];cv2.rectangle(preview,(x1,y1),(x2,y2),(0,255,0),3);cv2.putText(preview,item['pretty'],(x1,max(20,y1-5)),0,.6,(0,255,0),2)
        cv2.imwrite(str(OUT/f'phone_{tag}.jpg'),preview)
        report['models'][tag]=entry;(OUT/'comparison.json').write_text(json.dumps(report,indent=2),encoding='utf-8')
        print(tag,'phone',entry['phone'],flush=True)
        del model;gc.collect();torch.cuda.empty_cache()
    before=report['models']['current']['conditions'];after=report['models']['candidate']['conditions']
    report['changes']={c:{m:after[c][m]-before[c][m] for m in ('precision','recall','map50','map50_95')} for c in before}
    # This gate was fixed before evaluation. Do not select checkpoints on test results.
    gate=after['lowlight']['map50']>before['lowlight']['map50'] and after['normal']['map50']>=before['normal']['map50']-.02 and after['fan']['map50']>=before['fan']['map50']-.02
    old_phone=report['models']['current']['phone'];new_phone=report['models']['candidate']['phone']
    gate=gate and new_phone['matched']>=old_phone['matched'] and len(new_phone['extra'])<=len(old_phone['extra'])
    report['passes_preset_trial_gate']=gate
    (OUT/'comparison.json').write_text(json.dumps(report,indent=2),encoding='utf-8');print('TRIAL GATE:',gate,flush=True)

if __name__=='__main__':main()
