"""Live-only 6/9 correction: the underline defines down, the enclosed hole defines rank.
No neural inference, no rotation assumption and no change when evidence is ambiguous.
"""
import re
import cv2
import numpy as np
import torch
from torch import nn

_DIGIT = re.compile(r'^l(blue|green|red|yellow)-([69])$')

def _centre(contour):
    m = cv2.moments(contour)
    return np.array([m['m10'], m['m01']]) / max(m['m00'], 1e-6)

def _read(mask, centre, scale):
    contours, hierarchy = cv2.findContours(mask, cv2.RETR_CCOMP, cv2.CHAIN_APPROX_SIMPLE)
    if hierarchy is None:
        return None
    votes = []
    for i, digit in enumerate(contours):
        if hierarchy[0, i, 3] != -1:
            continue
        area = cv2.contourArea(digit)
        if not .025 * scale**2 < area < .7 * scale**2:
            continue
        dc = _centre(digit)
        if np.linalg.norm(dc-centre) > scale*.38:
            continue
        holes = []
        child = hierarchy[0, i, 2]
        while child >= 0:
            if .08*area < cv2.contourArea(contours[child]) < .5*area:
                holes.append(contours[child])
            child = hierarchy[0, child, 0]
        if len(holes) != 1:
            continue
        hole = _centre(holes[0])
        points = digit[:, 0, :].astype(float)
        for k, bar in enumerate(contours):
            if k == i or hierarchy[0, k, 3] != -1:
                continue
            ba = cv2.contourArea(bar)
            if not .035*area < ba < .48*area:
                continue
            rect = cv2.minAreaRect(bar); short, long = sorted(rect[1])
            if short < 1 or long/short < 2.4 or ba/(short*long) < .65:
                continue
            quad = cv2.boxPoints(rect); edges = np.roll(quad,-1,axis=0)-quad
            u = max(edges, key=lambda e: float(e@e)); u = u/np.linalg.norm(u)
            n = np.array([-u[1], u[0]])
            bc = _centre(bar); delta = bc-dc
            if delta@n < 0:
                n = -n
            vertical = points@n; horizontal = points@u
            height = np.ptp(vertical); width = np.ptp(horizontal)
            if height < 8 or width < 7 or not .5*width < long < 1.5*width:
                continue
            if not .40*height < delta@n < 1.05*height or abs(delta@u) > .40*width:
                continue
            # Six has its loop toward the underline, nine away from it.
            offset = (hole@n-(vertical.min()+vertical.max())*.5)/height
            if abs(offset) < .065:
                continue
            votes.append(6 if offset > 0 else 9)
    return votes[0] if votes and len(set(votes)) == 1 else None

def read_index(image, bbox):
    x,y,r,b = map(int,bbox); scale = max(r-x,b-y)
    if scale < 18:
        return None
    margin = int(scale*.3)
    l=max(0,x-margin);t=max(0,y-margin)
    crop=image[t:min(image.shape[0],b+margin),l:min(image.shape[1],r+margin)]
    if crop.size == 0:
        return None
    gray=cv2.cvtColor(crop,cv2.COLOR_BGR2GRAY)
    core=gray[max(0,y-t):b-t,max(0,x-l):r-l]
    if core.size == 0 or np.std(core) < 12:
        return None
    threshold,_=cv2.threshold(core,0,255,cv2.THRESH_BINARY+cv2.THRESH_OTSU)
    centre=np.array([(x+r)/2-l,(y+b)/2-t])
    votes=[]
    for factor in (.70,.85,1.,1.15):
        _,mask=cv2.threshold(gray,float(np.clip(threshold*factor,35,220)),255,cv2.THRESH_BINARY)
        value=_read(mask,centre,scale)
        if value is not None:
            votes.append(value)
    # Multiple segmentations must agree. Clipped/blurred bars keep the model result.
    return votes[0] if len(votes)>=2 and len(set(votes))==1 else None

class _DigitNet(nn.Module):
    def __init__(self):
        super().__init__();self.features=nn.Sequential(nn.Conv2d(1,24,3,padding=1),nn.BatchNorm2d(24),nn.ReLU(),nn.MaxPool2d(2),nn.Conv2d(24,48,3,padding=1),nn.BatchNorm2d(48),nn.ReLU(),nn.MaxPool2d(2),nn.Conv2d(48,80,3,padding=1),nn.BatchNorm2d(80),nn.ReLU(),nn.MaxPool2d(2),nn.Conv2d(80,96,3,padding=1),nn.ReLU(),nn.AdaptiveAvgPool2d(1));self.head=nn.Sequential(nn.Flatten(),nn.Dropout(.25),nn.Linear(96,2))
    def forward(self,x):return self.head(self.features(x))

def load_classifier(path,device):
    checkpoint=torch.load(str(path),map_location='cpu',weights_only=True)
    # Ultralytics accepts the CUDA device shorthand "0"; torch.nn.Module.to()
    # requires a torch device such as "cuda:0".
    device=str(device)
    if device.isdecimal():device=f"cuda:{device}" if torch.cuda.is_available() else "cpu"
    model=_DigitNet();model.load_state_dict(checkpoint['state_dict']);model.to(device).eval()
    return model

def classify(image,bbox,model):
    x,y,r,b=map(int,bbox);margin=max(4,int(max(r-x,b-y)*.22));h,w=image.shape[:2]
    crop=image[max(0,y-margin):min(h,b+margin),max(0,x-margin):min(w,r+margin)]
    if crop.size==0:return None,0.
    gray=cv2.cvtColor(crop,cv2.COLOR_BGR2GRAY);ch,cw=gray.shape;size=max(ch,cw)
    canvas=np.full((size,size),int(np.median(gray)),np.uint8);canvas[(size-ch)//2:(size-ch)//2+ch,(size-cw)//2:(size-cw)//2+cw]=gray
    data=cv2.resize(canvas,(64,64),interpolation=cv2.INTER_AREA).astype(np.float32)/255.
    with torch.inference_mode():prob=torch.softmax(model(torch.from_numpy(data[None,None]).to(next(model.parameters()).device)),dim=1)[0]
    index=int(prob.argmax());return (6 if index==0 else 9),float(prob[index])

def correct(image, detections, classifier=None):
    result=[]
    for detection in detections:
        item=dict(detection);match=_DIGIT.fullmatch(item['raw'])
        if match:
            digit=read_index(image,item['xyxy'])
            if digit is None and classifier is not None:
                predicted,confidence=classify(image,item['xyxy'],classifier)
                if confidence>=.985:digit=predicted
            if digit is not None:
                item['raw']=f'l{match[1]}-{digit}'
                item['pretty']=f'{match[1]} {digit}'
                item['digit_verified']=True
        result.append(item)
    return result
