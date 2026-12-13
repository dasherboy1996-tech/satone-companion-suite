import struct,collections
from pathlib import Path
import sys
# python rider.py <folder containing Boots.fit and Boots.meshbin> (requires numpy)
base=Path(sys.argv[1])
f=open(base/'Boots.meshbin','rb');g=open(base/'Boots.fit','rb');header=g.read(1604)
def read(fmt):return struct.unpack('<'+fmt,f.read(struct.calcsize('<'+fmt)))
def parts():
 for i in range(read('i')[0]):
  name=f.read(read('B')[0]).decode();color=read('3f');n=read('i')[0];v=list(struct.iter_unpack('<fff',f.read(12*n)));faces=read('%di'%read('i')[0]);w=g.read(n*32)
  yield name,color,v,faces,w
import numpy as np
from math import *
data=list(parts());out=[]
profile=np.array([[177,35,38,-2],[200,36,40,-4],[240,39,43,-7],[285,43,47,-10],[320,46,50,-12],[355,48,52,-13],[385,49,52,-13],[409,48,51,-11],[435,46,48,-7],[450,46,47,-5]])
def section(h):return [np.interp(h,profile[:,0],col) for col in profile.T[1:]]
def point(h,a,d=0):
 x,z,c=section(h);return np.array([67+(x+d)*cos(a),h,c+(z+d)*sin(a)])
def front(h,x,d):
 rx,rz,c=section(h);return np.array([67+x,h,c+rz*sqrt(1-(x/rx)**2)+d])
def rings(rows,closed=False):
 n=len(rows[0]);off=len(V)
 for row in rows:V.extend(row)
 for r in range(len(rows)-1+int(closed)):
  for j in range(n):
   a=off+r*n;b=off+(r+1)%len(rows)*n;k=(j+1)%n
   T.extend([a+j,b+j,b+k,a+j,b+k,a+k])
def tube(path,r,loop=False):
 p=np.array(path);ds=np.roll(p,-1,0)-np.roll(p,1,0)
 if not loop:ds[0]=p[1]-p[0];ds[-1]=p[-1]-p[-2]
 rows=[]
 for d,q in zip(ds,p):
  d=d/np.linalg.norm(d);e=np.cross(d,axis);e/=np.linalg.norm(e);b=np.cross(e,d)
  rows.append([q+r*(e*cos(a)+b*sin(a)) for a in np.arange(8)*pi/4])
 rings(rows,loop)
def save(name,color):
 v=np.array(V)*[side,1,1]/1000
 faces=np.array(T).reshape(-1,3)
 if side<0:faces=faces[:,::-1]
 out.append((prefix+name,color,v,faces.flatten(),weight*len(v)))
angles=np.arange(96)*pi/48
for side,prefix in [(1,'R_'),(-1,'L_')]:
 weight=struct.pack('<4i4f',23 if side==1 else 20,0,0,0,1,0,0,0)
 for name,c,v,t,w in data:
  if not name.startswith(prefix) or 'buckle' in name.lower() or 'collar' in name.lower() or 'pin' in name.lower():continue
  if 'Leather' in name:
   leather=(.205,.182,.178)
   out.append((name,leather,v[:2112],[i for tri in zip(*[iter(t)]*3) if max(tri)<2112 for i in tri],w[:2112*32]))
   V=[];T=[]
   old=np.array(v[2016:2112])*[1000*side,1000,1000]
   rows=[old]
   for h in range(181,442,5):
    m=min(1,(h-177)/39)
    rows.append([(1-m)*(q+[0,h-177,0])+m*point(h,a) for a,q in zip(angles,old)])
   for h,d in [(443,0),(444,-1),(444,-4),(441,-5),(423,-5)]:
    rows.append([point(h,a,d) for a in angles])
   rings(rows);save('Rider_shaft',leather)
  else:
   if 'laces' in name:c=(.105,.092,.092)
   if 'eyelet' in name:c=(.53,.49,.425)
   out.append((name,c,v,t,w))
 V=[];T=[]

 for band in [[(406,.1),(407,2),(408,3),(424,3),(425,2),(426,.1)],[(437,0),(439,1),(442,1),(443,0)]]:
  rings([[point(h,a,d) for a in angles] for h,d in band])
 axis=[0,0,1]
 for s in [-1,1]:tube([front(h,s*20,1.2) for h in range(173,440,3)],.85)
 save('Rider_trim',(.143,.121,.119))
 V=[];T=[]
 heights=[168]+list(range(187,437,19))
 for h in heights[1:]:
  for s in [-1,1]:
   tube([front(h+2.65*sin(a),s*14+2.65*cos(a),5 if 406<h<426 else 2) for a in angles[::4]],.92,True)
 axis=[1,0,0]
 def buckle(y,z):return point(y,z/49,5.5)
 path=[]
 for y,z,a0 in [(424,10,0),(424,-10,90),(408,-10,180),(408,10,270)]:
  for a in np.deg2rad(np.arange(a0,a0+90,15)):path.append(buckle(y+2*sin(a),z+2*cos(a)))
 tube(path,1.55,True);tube([buckle(416,z) for z in range(-11,5)],1.1)
 save('Rider_hardware',(.53,.49,.425))
 V=[];T=[];axis=[0,0,1]
 for lo,hi in zip(heights,heights[1:]):
  for s in [-1,1]:
   path=[]
   for q in np.linspace(0,1,19):
    h=lo+q*(hi-lo);x=s*14*(1-2*q)
    p=front(h,x,2.9+1.62*s*sin(pi*q)+3*min(1,max(0,(h-401)/5),max(0,(431-h)/5)))
    if lo==168:p+=(1-q)*np.array([-3,0,1])
    path.append(p)
   tube(path,1.42)
 save('Rider_laces',(.105,.092,.092))
with open('Rider.meshbin','wb') as m,open('Rider.fit','wb') as fit:
 fit.write(header);m.write(struct.pack('<i',len(out)))
 for name,c,v,t,w in out:
  b=name.encode();m.write(bytes([len(b)])+b+struct.pack('<3fi',*c,len(v))+np.asarray(v,'<f4').tobytes()+struct.pack('<i',len(t))+np.asarray(t,'<i4').tobytes());fit.write(w)


