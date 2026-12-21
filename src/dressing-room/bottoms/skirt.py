from leg import *
from math import *
parts=[]
def cloth(name,rgb,n,m,point):
 v=[];w=[];b=[];t=[]
 for i in range(n):
  for j in range(m):
   a=2*pi*j/m
   x,y,z=point(i/(n-1),a)
   v.append([x,y,z])
   k=min(1,max(0,(1.002-y)/.19));k=k*k*(3-2*k)
   s=min(1,max(0,.5+x/.22));s=s*s*(3-2*s)
   b.append([0,3,7,0]);w.append([1-k,k*(1-s),k*s,0])
   if i:
    l=i*m+j;r=i*m+(j+1)%m
    t.extend([[l-m,l,r],[l-m,r,r-m]])
 v=np.array(v,'f');t=np.array(t,'i');N=np.zeros_like(v)
 a,d,c=v[t].transpose(1,0,2)
 for j in range(3):np.add.at(N,t[:,j],np.cross(d-a,c-a))
 N/=np.linalg.norm(N,axis=1)[:,None]
 assert np.isfinite(N).all() and np.allclose(np.sum(w,axis=1),1)
 parts.append((name.encode(),rgb,v,N,np.array(b,'B'),np.array(w,'f'),t))
for i,(top,end,extra,color) in enumerate([(1.047,.641,0,(.51,.035,.085)),(1.03,.691,.017,(.74,.052,.11)),(1.034,.802,.029,(.81,.075,.124))]):
 def panel(t,a):
  y=top+(end-top)*t+.009*t*t*sin(7*a+i)+.006*t*t*sin(12*a-i)
  k=(1.05-y)/.41
  fl=extra*t*t+.011*t*t*cos(15*a+i)+.004*t*sin(8*a+2*t)+.005*i
  return ((.098+.104*k**.72+fl)*sin(a),y,.008+(.072+.071*k**.82+fl)*cos(a))
 cloth('Noel velvet '+str(i),color,17,112,panel)
 if i:
  def fur(t,a):
   x,y,z=panel(1,a);r=.016+.002*cos(36*a)+.001*sin(53*a+4*t)
   d=.004+r*sin(t*2*pi)
   return x+d*sin(a),y+r*cos(t*2*pi),z+d*cos(a)
  cloth('Ivory trim '+str(i),(1,.955,.927),11,168,fur)
with open('NoelSkirt','wb') as f:
 f.write(b'SSH1'+struct.pack('i',len(parts)))
 for name,rgb,v,N,b,w,t in parts:
  f.write(bytes([len(name)])+name+struct.pack('3fii',*rgb,len(v),t.size))
  for a in [v,N,b,w,t]:a.tofile(f)
print([len(x[1]) for x in leg('NoelSkirt')])
