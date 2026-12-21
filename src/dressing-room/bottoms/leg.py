import numpy as np,struct
def leg(path):
 f=open(path,'rb')
 assert f.read(4)==b'SSH1'
 out=[]
 for i in range(struct.unpack('i',f.read(4))[0]):
  h=f.read(1);h+=f.read(h[0]+12)
  n,l=struct.unpack('ii',f.read(8))
  v,N=[np.fromfile(f,'3f',n) for _ in range(2)]
  b=np.fromfile(f,'4B',n);w=np.fromfile(f,'4f',n)
  t=np.fromfile(f,'3i',l//3)
  out.append((h,v,N,b,w,t))
 assert not f.read()
 return out
if __name__=='__main__':
 for p in ['Leg','Cuff']:
  for h,v,N,b,w,t in leg('backup/'+p+'ContinuousBare'):
   print(h,len(v),v.min(0),v.max(0),np.unique(b[v[:,1]<.12,0]),np.unique(v[(v[:,1]>.1)&(v[:,1]<.14),1].round(3))[:10])
