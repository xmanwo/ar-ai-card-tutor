"""Image evidence for ownership of opposite UNO indices; equal names alone never establish ownership."""
import math
from collections import Counter
import cv2
import numpy as np

def _colour(label):
    for colour in ('blue','green','red','yellow'):
        if label.startswith('l'+colour):return colour
    return 'wild'

def _faces(frame):
    h,w=frame.shape[:2];scale=min(1.,960/max(h,w))
    small=cv2.resize(frame,None,fx=scale,fy=scale,interpolation=cv2.INTER_AREA) if scale<1 else frame
    hsv=cv2.cvtColor(small,cv2.COLOR_BGR2HSV);hue,saturation,value=cv2.split(hsv)
    masks={
        'red':(((hue<13)|(hue>168))&(saturation>85)&(value>35)),
        'yellow':((hue>=13)&(hue<40)&(saturation>80)&(value>40)),
        'green':((hue>=40)&(hue<90)&(saturation>65)&(value>30)),
        'blue':((hue>=90)&(hue<=138)&(saturation>65)&(value>30)),
        'wild':(value<85),
        # UNO's white central oval can split its coloured face into two separate regions.
        # The outer white border provides a rotation-invariant enclosing card contour.
        '*':((saturation<65)&(value>170)),
    }
    result=[]
    for colour,mask in masks.items():
        # RETR_EXTERNAL ignores glyph/oval holes; a white border separates adjacent cards.
        contours,_=cv2.findContours(np.uint8(mask)*255,cv2.RETR_EXTERNAL,cv2.CHAIN_APPROX_SIMPLE)
        for contour in contours:
            if cv2.contourArea(contour)<250:continue
            rect=cv2.minAreaRect(contour);a,b=rect[1]
            if min(a,b)<16 or max(a,b)>max(small.shape[:2])*.95:continue
            aspect=min(a,b)/max(a,b)
            if not .40<aspect<.90 or cv2.contourArea(contour)/(a*b)<.68:continue
            quad=cv2.boxPoints(rect)/scale;centre=np.mean(quad,axis=0)
            u=quad[1]-quad[0];v=quad[3]-quad[0];lu=np.linalg.norm(u);lv=np.linalg.norm(v)
            face_colour=colour
            if colour=='*':
                local=quad*scale;l,t=np.maximum(0,np.floor(local.min(axis=0)).astype(int));right,bottom=np.minimum([hue.shape[1],hue.shape[0]],np.ceil(local.max(axis=0)).astype(int)+1)
                inside=np.zeros((bottom-t,right-l),np.uint8);cv2.fillConvexPoly(inside,np.int32(local-[l,t]),1);inside=inside.astype(bool)
                scores={c:int(np.count_nonzero(masks[c][t:bottom,l:right]&inside)) for c in ('red','yellow','green','blue','wild')}
                face_colour=max(scores,key=scores.get)
                if scores[face_colour]<a*b*.12:continue
            result.append((face_colour,quad,centre,u/lu,v/lv,float(lu),float(lv)))
    return result

def _quad_score(a,b,colour,faces):
    best=None
    for face_colour,quad,centre,u,v,width,height in faces:
        if face_colour!=colour:continue
        pa=np.array(a)-centre;pb=np.array(b)-centre
        av=np.array([pa@u/width,pa@v/height]);bv=np.array([pb@u/width,pb@v/height])
        if np.max(np.abs(av))>.55 or np.max(np.abs(bv))>.55:continue
        # The two glyphs lie near opposite corners of ONE observed coloured card face.
        if np.min(np.abs(av-bv))<.32 or av[0]*bv[0]>=0 or av[1]*bv[1]>=0:continue
        error=float(np.linalg.norm(av+bv))
        if error>.22:continue
        score=error
        if best is None or score<best:best=score
    return best

def _appearance(frame,a,b):
    patches=[]
    for item in (a,b):
        x1,y1,x2,y2=map(int,item['xyxy']);h,w=frame.shape[:2]
        if x1<0 or y1<0 or x2>w or y2>h or min(x2-x1,y2-y1)<10:return False
        crop=frame[y1:y2,x1:x2]
        gray=cv2.resize(cv2.cvtColor(crop,cv2.COLOR_BGR2GRAY),(40,40),interpolation=cv2.INTER_AREA)
        if np.std(gray)<15:return False
        patches.append(gray)
    def correlation(x,y):
        x=x.astype(np.float32)-np.mean(x);y=y.astype(np.float32)-np.mean(y)
        return float(np.sum(x*y)/(np.linalg.norm(x)*np.linalg.norm(y)+1e-6))
    upright=correlation(patches[0],patches[1]);opposite=correlation(patches[0],cv2.rotate(patches[1],cv2.ROTATE_180))
    # Symmetric digits (0/8/Skip) cannot prove orientation and need a card-face boundary.
    return opposite>.86 and opposite-upright>.18

def pair_visible_corners(frame,detections,debug=False):
    if len(detections)<2:return detections
    if max(Counter(item['raw'] for item in detections).values())<2:return detections
    faces=_faces(frame);candidates=[]
    for i,a in enumerate(detections):
        ax1,ay1,ax2,ay2=a['xyxy'];ac=((ax1+ax2)/2,(ay1+ay2)/2);sa=max(ax2-ax1,ay2-ay1)
        for j in range(i+1,len(detections)):
            b=detections[j]
            if a['raw']!=b['raw']:continue
            bx1,by1,bx2,by2=b['xyxy'];bc=((bx1+bx2)/2,(by1+by2)/2);sb=max(bx2-bx1,by2-by1)
            if min(sa,sb)<=0 or max(sa,sb)/min(sa,sb)>2:continue
            distance=math.dist(ac,bc)/((sa+sb)/2)
            if distance<1.6 or distance>18:continue
            score=_quad_score(ac,bc,_colour(a['raw']),faces)
            if score is not None:candidates.append((0,score,i,j,'observed-card-face'))
            elif distance>=2.4 and _appearance(frame,a,b):candidates.append((1,abs(distance-4),i,j,'opposite-glyph-appearance'))
    used=set();drop=set()
    for _,score,i,j,reason in sorted(candidates):
        if i in used or j in used:continue
        used.update((i,j))
        keep=min((i,j),key=lambda k:(detections[k]['xyxy'][1]+detections[k]['xyxy'][3],detections[k]['xyxy'][0]))
        drop.add(j if keep==i else i)
        if debug:print(f'  [visual pair] {i}+{j}: {reason}, error={score:.3f}; keep {keep}',flush=True)
    return [item for i,item in enumerate(detections) if i not in drop]
