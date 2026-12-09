"""Spatial evidence for Live only: the existing hand crop and its disjoint outside view."""
import math
import cv2
import numpy as np
import corner_pairing
import live_digit_orientation

def parse_roi(text,width,height):
    try:
        parts=text.split(',')
        if len(parts)!=4:raise ValueError()
        x,y,w,h=map(int,parts)
        if x<0 or y<0 or w<32 or h<32 or x+w>width or y+h>height:raise ValueError()
        return x,y,w,h
    except (AttributeError,TypeError,ValueError):raise ValueError('hand_roi must be x,y,width,height inside the scene image')

def intersects(box,roi,margin=0):
    x,y,w,h=roi;l,t,r,b=box
    return min(r,x+w+margin)>max(l,x-margin) and min(b,y+h+margin)>max(t,y-margin)

def outside_image(image,roi):
    result=image.copy();x,y,w,h=roi
    result[y:y+h,x:x+w]=0
    return result

def annotate_ownership(image,detections):
    """Keep raw index boxes; a conservative whole-face estimate only informs draw checks."""
    faces=corner_pairing._faces(image) if detections else []
    result=[]
    for detection in detections:
        item=dict(detection);l,t,r,b=item['xyxy'];centre=np.array([(l+r)/2,(t+b)/2]);glyph=max(r-l,b-t)
        candidates=[]
        for colour,quad,face_centre,u,v,width,height in faces:
            if colour!=corner_pairing._colour(item['raw']):continue
            if not 2.2<=max(width,height)/max(1,glyph)<=15:continue
            local=centre-face_centre
            if abs(local@u)>width*.52 or abs(local@v)>height*.52:continue
            candidates.append((width*height,quad))
        if candidates:
            _,quad=max(candidates,key=lambda x:x[0]);minimum=quad.min(axis=0);maximum=quad.max(axis=0)
            item['owner_box']=np.r_[minimum,maximum].astype(float).tolist()
            item['owner_quad']=quad.astype(float).reshape(-1).tolist()
            sides=[np.linalg.norm(quad[(k+1)%4]-quad[k]) for k in range(4)]
            aspect=min(sides)/max(sides)
            item['ownership_confidence']=.85 if abs(aspect-.645)<.13 else .55
        result.append(item)
    # Frame-local common-body evidence, also valid when two symbols were classified differently.
    for i,a in enumerate(result):
        box=a.get('owner_box')
        if box is None:continue
        for j,b in enumerate(result):
            if i==j or b.get('owner_box') is None:continue
            other=b['owner_box'];inter=max(0,min(box[2],other[2])-max(box[0],other[0]))*max(0,min(box[3],other[3])-max(box[1],other[1]))
            area=(box[2]-box[0])*(box[3]-box[1]);area2=(other[2]-other[0])*(other[3]-other[1])
            if inter/max(1,area+area2-inter)>.72:a['duplicate_suspect']=True
    return result

def correct_digits(image,detections,classifier=None):
    corrected=live_digit_orientation.correct(image,detections,classifier)
    return corner_pairing.pair_visible_corners(image,corrected)

def outside_detections(detector,model,image,roi,conf,device,classifier=None):
    masked=outside_image(image,roi)
    detections=detector.detect_multiscale(model,masked,scales=(416,640),conf=conf,device=device)
    # Use the original pixels for card-face ownership. Never accept a symbol or body that
    # intersects the hand zone, including a held card whose other index pokes past its crop.
    detections=correct_digits(image,detections,classifier)
    detections=annotate_ownership(image,detections)
    return [d for d in detections if not intersects(d['xyxy'],roi,4) and
            (d.get('owner_box') is None or not intersects(d['owner_box'],roi,2))]

def payload(item,index):
    return {'id':index,'raw_label':item['raw'],'label':item['pretty'].title(),'confidence':float(item['conf']),
        'bbox_xyxy':list(item['xyxy']),'owner_bbox_xyxy':item.get('owner_box'),
        'owner_quad_xy':item.get('owner_quad'),'duplicate_suspect':bool(item.get('duplicate_suspect',False)),
        'ownership_confidence':item.get('ownership_confidence',0.)}
