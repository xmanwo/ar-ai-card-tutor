"""Train a small 6-vs-9 classifier from real Quest corner crops."""
import random, re, json
from pathlib import Path
import cv2, numpy as np, torch
from torch import nn
from torch.utils.data import Dataset, DataLoader
ROOT=Path(__file__).resolve().parents[1]; DATA=ROOT/'data/quest_digit_crops_v1'; OUT=ROOT/'training_runs/quest_digit_orientation_20261208'
SEED=61208;random.seed(SEED);np.random.seed(SEED);torch.manual_seed(SEED)
DEVICE='cuda' if torch.cuda.is_available() else 'cpu'
files=[]
for label in ('6','9'):
 for p in (DATA/label).glob('*.jpg'):
  # Group adjacent camera frames into the same split by 60-second capture window.
  m=re.match(r'hand_(\d+)_',p.name)
  group=int(m.group(1))//60_000_000_000 if m else hash(p.name)%10_000
  files.append((p,int(label),group))
groups=sorted({x[2] for x in files});random.shuffle(groups);held=set(groups[:max(1,round(len(groups)*.2))])
train=[x for x in files if x[2] not in held];val=[x for x in files if x[2] in held]
if min(sum(y==k for _,y,_ in train) for k in (6,9))<80:raise SystemExit('Not enough training examples per class')
class Crops(Dataset):
 def __init__(self,items,augment):self.items=items;self.augment=augment
 def __len__(self):return len(self.items)
 def __getitem__(self,i):
  p,y,_=self.items[i];im=cv2.imread(str(p),cv2.IMREAD_GRAYSCALE)
  if im is None:raise RuntimeError(p)
  h,w=im.shape;size=max(h,w);canvas=np.full((size,size),int(np.median(im)),np.uint8);canvas[(size-h)//2:(size-h)//2+h,(size-w)//2:(size-w)//2+w]=im
  im=cv2.resize(canvas,(64,64),interpolation=cv2.INTER_AREA).astype(np.float32)/255
  if self.augment:
   angle=random.uniform(0,360);m=cv2.getRotationMatrix2D((31.5,31.5),angle,1);im=cv2.warpAffine(im,m,(64,64),borderValue=float(np.median(im)))
   if random.random()<.5:im=im*random.uniform(.55,1.35)
   if random.random()<.5:im=np.clip((im-.5)*random.uniform(.75,1.3)+.5,0,1)
  return torch.from_numpy(np.ascontiguousarray(im[None])).float(),torch.tensor(0 if y==6 else 1)
class Net(nn.Module):
 def __init__(self):
  super().__init__();self.features=nn.Sequential(nn.Conv2d(1,24,3,padding=1),nn.BatchNorm2d(24),nn.ReLU(),nn.MaxPool2d(2),nn.Conv2d(24,48,3,padding=1),nn.BatchNorm2d(48),nn.ReLU(),nn.MaxPool2d(2),nn.Conv2d(48,80,3,padding=1),nn.BatchNorm2d(80),nn.ReLU(),nn.MaxPool2d(2),nn.Conv2d(80,96,3,padding=1),nn.ReLU(),nn.AdaptiveAvgPool2d(1));self.head=nn.Sequential(nn.Flatten(),nn.Dropout(.25),nn.Linear(96,2))
 def forward(self,x):return self.head(self.features(x))
OUT.mkdir(parents=True,exist_ok=True);train_loader=DataLoader(Crops(train,True),batch_size=64,shuffle=True,num_workers=0);val_loader=DataLoader(Crops(val,False),batch_size=128,shuffle=False,num_workers=0)
net=Net().to(DEVICE);opt=torch.optim.AdamW(net.parameters(),lr=.001,weight_decay=.0005);best=0.;history=[]
for epoch in range(24):
 net.train();loss_sum=0
 for x,y in train_loader:
  x=x.to(DEVICE);y=y.to(DEVICE);opt.zero_grad(set_to_none=True);loss=nn.functional.cross_entropy(net(x),y);loss.backward();opt.step();loss_sum+=loss.item()*len(y)
 net.eval();correct=total=0
 with torch.no_grad():
  for x,y in val_loader:
   pred=net(x.to(DEVICE)).argmax(1).cpu();correct+=int((pred==y).sum());total+=len(y)
 accuracy=correct/max(1,total);history.append({'epoch':epoch+1,'train_loss':loss_sum/len(train),'val_accuracy':accuracy})
 if accuracy>best:
  best=accuracy;torch.save({'state_dict':net.cpu().state_dict(),'classes':['6','9'],'input_size':64,'val_accuracy':best,'train_count':len(train),'val_count':len(val)},OUT/'best.pt');net.to(DEVICE)
 print(f'epoch {epoch+1:02d}/24 loss={loss_sum/len(train):.4f} val={accuracy:.4f}',flush=True)
with open(OUT/'metrics.json','w') as f:json.dump({'device':DEVICE,'train':len(train),'val':len(val),'class_train':{str(k):sum(y==k for _,y,_ in train) for k in (6,9)},'class_val':{str(k):sum(y==k for _,y,_ in val) for k in (6,9)},'best_val_accuracy':best,'history':history},f,indent=2)
print('saved',OUT/'best.pt','best_val_accuracy',best,flush=True)
