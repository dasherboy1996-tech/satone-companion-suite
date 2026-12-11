import json,struct,sys
from pathlib import Path

import numpy as np

root=Path(__file__).resolve().parent
style=sys.argv[1] if len(sys.argv)>1 else 'Shorts'
base='Charcoal_Pleated_Skirt' if style=='Skirt' else 'Warm_Gray_Curved_Waist_Shorts'
src=root/'assets'/(base+'.glb')
raw=src.read_bytes()
size=struct.unpack_from('<I',raw,12)[0]
doc=json.loads(raw[20:20+size]); buf=raw[28+size:]
def read(i):
    a=doc['accessors'][i]; v=doc['bufferViews'][a['bufferView']]
    ar=np.frombuffer(buf, {5126:'<f4',5123:'<u2',5125:'<u4'}[a['componentType']],a['count']*{'VEC3':3,'SCALAR':1}[a['type']],v.get('byteOffset',0)+a.get('byteOffset',0))
    return ar.copy().reshape(a['count'],-1)
parts={}
def smooth(a,b,x):
    t=np.clip((x-a)/(b-a),0,1)
    return t*t*(3-2*t)

denim_colors={
    'Brushed cotton':('Indigo denim',[.038,.071,.119]),
    'Crossgrain cotton':('Denim waistband and cuffs',[.029,.050,.087]),
    'Inset pocket edge':('Denim pocket edge',[.023,.041,.070]),
    'Double needle':('Ochre topstitch',[.30,.179,.080]),
}

def reshape(coords):
    v=coords.copy()
    x,y,z=coords.T
    if style=='Skirt':
        drop=np.clip((1.065-y)/.342,0,1)
        tucked=(1-smooth(.36,.81,drop))*(1-smooth(.0,.065,z))
        # Retain waist placement while moving the waistband under the shirt.
        v[:,1]=y-.047-.055*drop-.017*tucked
        v[:,0]=x*(.89+.035*drop-.27*tucked)
        v[:,2]=z*(.84-.07*drop-.28*tucked)
        # Preserve room for the hip and binding even inside a recessed pleat.
        h=v[:,1]
        clearance=smooth(.816,.85,h)*(1-smooth(.97,1.005,h))
        distance=np.hypot(v[:,0]/.128,(v[:,2]-.006)/.071)
        expand=1+clearance*np.maximum(0,1/np.maximum(distance,.01)-1)
        v[:,0]*=expand
        v[:,2]=.006+(v[:,2]-.006)*expand
    elif style=='Denim':
        # Blend the original divided seat into more closely fitted thigh tubes.
        t=np.clip((.884-y)/.116,0,1)
        fit=t*t*(3-2*t)
        new_y=y-.115*t
        center=np.sign(x)*np.interp(new_y,[.650,.750,.815,.884],[.073,.077,.079,.080])
        shape=np.interp(new_y,[.650,.718,.770,.815,.884],[.75,.81,.85,.86,.88])
        v[:,0]=x+(center+(x-np.sign(x)*.079)*shape-x)*fit
        v[:,1]=new_y-.014*(1-t)*np.clip((y-.91)/.12,0,1)
        v[:,2]=z+(.006+(z-.009)*shape-z)*fit
    return v

for node in doc['nodes']:
    if style in ('Stripe','Bloomers') or style.startswith(('Leg','Cuff')) or 'mesh' not in node:continue
    if any(k in node for k in ('matrix','translation','scale','rotation')):raise ValueError(node['name'])
    for p in doc['meshes'][node['mesh']]['primitives']:
        mat=doc['materials'][p['material']]
        lining=style in ('Stripe','Liner')
        if lining and not mat['name'].startswith(('Brushed cotton','Crossgrain cotton')):continue
        if lining and not node['name'].startswith('Opaque cotton shell'):continue
        v=read(p['attributes']['POSITION']); n=read(p['attributes']['NORMAL']); tr=read(p['indices']).reshape(-1,3)
        name=mat['name']; color=mat['pbrMetallicRoughness']['baseColorFactor'][:3]
        if style in ('Skirt','Denim'):
            transformed=reshape(v)
            # Transform directions by the local derivative of the shape change.
            if style=='Skirt':
                delta=1e-4
                d=[(reshape(v+np.eye(3,dtype=v.dtype)[i]*delta)-transformed)/delta for i in range(3)]
                n=n[:,0,None]*np.cross(d[1],d[2])+n[:,1,None]*np.cross(d[2],d[0])+n[:,2,None]*np.cross(d[0],d[1])
                n/=np.maximum(np.linalg.norm(n,axis=1)[:,None],1e-8)
            else:
                n=n*np.array([1.16,.68,1.16])
                n/=np.linalg.norm(n,axis=1)[:,None]
            v=transformed
        if style=='Denim':
            name,color=denim_colors.get(name.split(' · ')[0],(name,color))
        if lining:
            x,y,z=v.copy().T
            rim=1-smooth(.791,.876,y)
            target_y=.734+(y-.768)*(.319/.268)
            v[:,1]=target_y
            cx=np.interp(target_y,[.718,.770,.811],[.075,.078,.079])
            rx=np.interp(target_y,[.718,.770,.811],[.053,.056,.055])
            cz=np.interp(target_y,[.718,.770,.811],[.003,.005,.007])
            rz=np.interp(target_y,[.718,.770,.811],[.052,.055,.053])
            dx=(np.abs(x)-.079)/.073
            dz=(z-.009)/.077
            radius=np.maximum(np.hypot(dx,dz),.01)
            clearance=.0007
            v[:,0]=(1-rim)*x*.88+rim*np.sign(x)*(cx+(rx+clearance)*dx/radius)
            v[:,2]=(1-rim)*(.009+(z-.009)*.81)+rim*(cz+(rz+clearance)*dz/radius)
            # Recompute normals on the reshaped leg openings, preserving the export's winding.
            old=read(p['attributes']['POSITION'])
            sign=np.sign(np.sum(np.cross(old[tr[:,1]]-old[tr[:,0]],old[tr[:,2]]-old[tr[:,0]])*n[tr[:,0]]))
            face=sign*np.cross(v[tr[:,1]]-v[tr[:,0]],v[tr[:,2]]-v[tr[:,0]])
            rebuilt=np.zeros_like(n)
            for column in tr.T:np.add.at(rebuilt,column,face)
            lengths=np.linalg.norm(rebuilt,axis=1)
            valid=lengths>1e-12
            n[valid]=rebuilt[valid]/lengths[valid,None]
            name='Opaque graphite liner'
            color=[.035,.029,.038]
        parts.setdefault(name,[]).append((v,n,tr,color))
# Sample the existing foot's upper contour so both surfaces meet at its seam.
def bare_contour():
    source=root/'assets/Barefoot.meshbin'
    with source.open('rb') as f:
        f.read(4)
        f.read(f.read(1)[0])
        f.read(12)
        count=struct.unpack('<i',f.read(4))[0]
        verts=np.frombuffer(f.read(12*count),'<f4').reshape(-1,3)
    ring=verts[(verts[:,1]>.38698)&(verts[:,0]>0)][:,[0,2]]
    center=np.array([.0673,-.014])
    angles=np.arctan2(*(ring-center).T)
    radius=np.linalg.norm(ring-center,axis=1)
    # The cap contributes internal samples. Keep the outside of each sector.
    sample=np.arange(48)*2*np.pi/48
    return np.array([radius[np.abs(np.angle(np.exp(1j*(angles-a))))<.086].max()
                     for a in sample])

bare_ring=bare_contour() if style.endswith('Bare') else None
def tube(name,levels,side,color):
    v=[];tri=[];N=48
    for i,(y,cx,cz,rx,rz) in enumerate(levels):
        for j in range(N):
            t=2*np.pi*j/N
            x=rx*np.sin(t); z=rz*np.cos(t)
            if bare_ring is not None and y<=.404:
                shape=bare_ring[j]
                shrink=.987 if y<.387 else 1.0
                blend=np.clip((.405-y)/.018,0,1)
                x=x*(1-blend)+shape*np.sin(t)*shrink*blend
                z=z*(1-blend)+shape*np.cos(t)*shrink*blend
            v.append([side*(cx+x),y,cz+z])
            if i:
                a=(i-1)*N+j;b=(i-1)*N+(j+1)%N
                face=[(a,b,b+N),(a,b+N,a+N)]
                tri.extend(face if side>=0 else [f[::-1] for f in face])
    if style.startswith('Leg'):
        top=len(v)-N
        v.append(np.mean(v[top:],axis=0))
        face=[(top+j,top+(j+1)%N,len(v)-1) for j in range(N)]
        tri.extend(face if side>=0 else [f[::-1] for f in face])
    v=np.array(v);tri=np.array(tri);n=np.zeros_like(v)
    for f in tri:
        q=v[f]; n[f]+=np.cross(q[1]-q[0],q[2]-q[0])
    n/=np.linalg.norm(n,axis=1)[:,None]
    parts.setdefault(name,[]).append((v,n,tri,color))
upper=[(.440,.067,-.007,.039,.040),(.478,.068,.001,.035,.035),
       (.498,.068,.004,.037,.036),(.516,.069,.004,.038,.037),(.548,.070,.001,.039,.039),
       (.600,.071,-.001,.043,.043),(.667,.073,.000,.048,.047),(.718,.075,.003,.053,.052),
       (.770,.078,.005,.056,.055),(.811,.079,.007,.055,.053),
       (.85,.081,.010,.049,.048),(.882,.080,.013,.041,.042),
       (.921,.075,.013,.028,.031),(.936,.073,.013,.019,.023)]
if style.endswith('Bare'):
    lower=[(.384,.0673,-.014,.038,.041),(.387,.0673,-.014,.040,.043),
           (.404,.0672,-.013,.040,.043),(.421,.067,-.010,.040,.041)]
else:
    lower=[(.373,.067,-.013,.035,.038),(.385,.067,-.013,.037,.040),
           (.398,.067,-.012,.038,.041),(.420,.067,-.009,.039,.041)]
if style.startswith(('Leg','Cuff')):
    levels=lower+(upper[:3] if style.startswith('Cuff') else upper)
    color=[.845,.533,.422]
    for side in (-1,1):tube('Leg skin',levels,side,color)
if style=='Shorts':tube('Waist skin',[(1.001,0,.009,.104,.061),(1.014,0,.009,.110,.070),(1.050,0,.009,.101,.071),(1.079,0,.009,.093,.061)],0,[.86,.59,.49])
def build_reference_briefs():
    # Two full thigh rings converge along one medial seam. Above it the two
    # outer semicircles form a single hip ring. Material boundaries share positions.
    count=64
    colors={'Pink stripes':[1,1,1],'Rose binding':[.77,.37,.42],
            'Thigh root':[.845,.533,.422]}
    for name in colors:parts[name]=[]
    for side in (-1,1):
        angle=np.arange(count)*2*np.pi/count
        sn,cs=np.sin(angle),np.cos(angle)
        base=np.column_stack((.080+.053*sn,np.full(count,.825),.008+.051*cs))
        saddle=np.column_stack((.111*np.maximum(sn,0),.880+.053*np.maximum(sn,0),.006+.054*cs))
        # Curved leg openings rising toward the side seam.
        opening=.46+.45*(sn+1)/2
        rows=[]
        for t in (0,.25,.5,.75,1):
            rows.append(base+(saddle-base)*(opening*t)[:,None])
        for u in (.07,.28,.50,.75,1):
            rows.append(base+(saddle-base)*(opening+(1-opening)*u)[:,None])
        waist=saddle[:count//2+1].copy()
        waist[:,0]*=.87
        waist[:,2]=.006+(waist[:,2]-.006)*.84
        waist[:,1]=.957+.012*np.maximum(sn[:count//2+1],0)
        for t in (.25,.5,.75,.87,1):
            rows.append(saddle[:len(waist)]+t*(waist-saddle[:len(waist)]))
        points=np.concatenate(rows)
        points[:,0]*=side
        faces={name:[] for name in colors}
        offset=0
        for i,(lo,hi) in enumerate(zip(rows,rows[1:])):
            name='Thigh root' if i<4 else 'Rose binding' if i in (4,13) else 'Pink stripes'
            upper=offset+len(lo)
            for j in range(count if len(hi)==count else len(hi)-1):
                k=(j+1)%len(hi)
                faces[name].extend(((offset+j,offset+k,upper+k),(offset+j,upper+k,upper+j)))
            offset=upper
        normals=np.zeros_like(points)
        for name in faces:
            f=np.asarray(faces[name])[:,::side]
            faces[name]=f
            cross=np.cross(points[f[:,1]]-points[f[:,0]],points[f[:,2]]-points[f[:,0]])
            for col in f.T:np.add.at(normals,col,cross)
        normals/=np.maximum(np.linalg.norm(normals,axis=1,keepdims=True),1e-9)
        for name,f in faces.items():
            used,idx=np.unique(f,return_inverse=True)
            parts[name].append((points[used],normals[used],idx.reshape(-1,3),colors[name]))
if style=='Stripe':build_reference_briefs()

def build_bloomers():
    # Each leg gathers into its own cuff; the two medial edges meet under the seat.
    count=144
    angle=np.arange(count)*2*np.pi/count
    sn,cs=np.sin(angle),np.cos(angle)
    wave=np.cos(12*angle)
    palette={'Pearl cotton':[.82,.705,.658],'Gathered band':[.74,.61,.56],
             'Ivory lace':[.97,.95,.90]}
    def surface(name,rows,side):
        vertices=np.concatenate(rows)
        vertices[:,0]*=side
        faces=[]
        offset=0
        for lo,hi in zip(rows,rows[1:]):
            top=offset+len(lo)
            for j in range(count if len(hi)==count else len(hi)-1):
                k=(j+1)%len(hi)
                faces.extend(((offset+j,offset+k,top+k),(offset+j,top+k,top+j)))
            offset=top
        tri=np.asarray(faces)[:,::side]
        n=np.zeros_like(vertices)
        fn=np.cross(vertices[tri[:,1]]-vertices[tri[:,0]],vertices[tri[:,2]]-vertices[tri[:,0]])
        for column in tri.T:np.add.at(n,column,fn)
        n/=np.maximum(1e-9,np.linalg.norm(n,axis=1,keepdims=True))
        parts.setdefault(name,[]).append((vertices,n,tri,palette[name]))
    for side in (-1,1):
        def ring(y,rx,rz,pleat=0):
            # Keep opposing cuffs out of one another at the inner thigh.
            x=.078+(rx+pleat*wave)*sn
            return np.column_stack((np.maximum(.003,x),y+0*sn,.005+(rz+pleat*wave)*cs))
        rings=[ring(y,rx,rz,g) for y,rx,rz,g in [
            (.725,.057,.058,.0005),(.735,.059,.060,.001),(.744,.066,.068,.003),
            (.759,.078,.081,.005),(.785,.085,.089,.005),(.815,.088,.093,.004),
            (.843,.085,.092,.003)]]
        saddle=np.column_stack((.162*np.maximum(0,sn),.865+.040*np.maximum(0,sn),.005+.100*cs))
        rings.extend([.5*(rings[-1]+saddle),saddle])
        half=count//2+1
        for y,rx,rz in [(.935,.154,.098),(.957,.145,.092),(.973,.128,.083),(.982,.119,.077)]:
            rings.append(np.column_stack((rx*sn[:half],np.full(half,y),.005+rz*cs[:half])))
        surface('Pearl cotton',rings,side)
        surface('Gathered band',[ring(.723,.058,.059),ring(.728,.059,.060),ring(.735,.059,.060)],side)
        def trim(y):
            return ring(y,.060+(.727-y)*.24,.061+(.727-y)*.24)
        for h in [.725+0*sn,.716+.006*wave,.716-.006*wave,.709-.006*wave]:
            surface('Ivory lace',[trim(h-.0013),trim(h+.0013)],side)
        belt=[]
        for y,rx,rz in [(.979,.122,.079),(.984,.122,.079),(.995,.119,.077),(1.000,.119,.077)]:
            belt.append(np.column_stack((rx*sn[:half],np.full(half,y),.005+rz*cs[:half])))
        surface('Gathered band',belt,side)
if style=='Bloomers':build_bloomers()

def weights(v,name):
    x,y=v[:,:2].T
    thigh=1-smooth(.867,1.000,y)
    knee=1-smooth(.449,.550,y)
    spine=smooth(.977,1.079,y)*.90
    right=smooth(-.034,.034,x)
    # Inner hems must stay on their corresponding thigh even with legs far apart.
    right=np.where(y<.867,(x>=0).astype(float),right)
    if style=='Skirt' and name!='Leg skin':
        # Adjacent pleats use nearly the same blend across the centre of the lap.
        right=.5+.45*(2*smooth(-.165,.165,x)-1)
        front=smooth(-.067,.040,v[:,2])
        flank=smooth(.080,.155,np.abs(x))*smooth(-.105,-.023,v[:,2])
        thigh=(1-smooth(.865,1.018,y))*(.38+.60*np.maximum(front,flank*.69))
    elif style=='Stripe':
        # The shared saddle follows the pelvis as the thighs separate.
        thigh*=1-.70*smooth(.840,.925,y)*(1-smooth(.018,.070,np.abs(x)))
    full=np.zeros((len(v),15))
    full[:,0]=(1-thigh)*(1-spine);full[:,1]=(1-thigh)*spine
    for f,b in [(right,7),(1-right,3)]:
        full[:,b]=thigh*f*(1-knee);full[:,b+1]=thigh*f*knee
    ids=np.argsort(-full,axis=1)[:,:4];w=np.take_along_axis(full,ids,axis=1);w/=w.sum(axis=1)[:,None]
    assert np.isfinite(w).all() and np.max(abs(w.sum(axis=1)-1))<1e-5
    return ids,w
with (root/(style+'.bin')).open('wb') as out:
    out.write(b'SSH1'+struct.pack('<I',len(parts)))
    for name,prims in parts.items():
        vs=[];ns=[];ts=[];off=0
        for v,n,tr,col in prims:
            vs.append(v);ns.append(n);ts.append(tr.astype(int)+off);off+=len(v)
        v=np.concatenate(vs);n=np.concatenate(ns);tr=np.concatenate(ts)
        ids,w=weights(v,name)
        # Ensure the inside of the leg remains visible at open cuffs.
        if style=='Bloomers' or name.startswith(('Leg skin','Pink stripes','Opaque graphite liner')):
            tr=np.concatenate((tr,tr[:,[0,2,1]]))
        assert np.isfinite(v).all() and tr.min()>=0 and tr.max()<len(v)
        # Convert the GLB's linear base colors to the Unity material picker colors.
        col=np.where(np.array(col)<=.0031308,np.array(col)*12.92,1.055*np.array(col)**(1/2.4)-.055)
        label=name.encode();out.write(struct.pack('<B',len(label))+label+struct.pack('<3fii',*col,len(v),tr.size))
        out.write(v.astype('<f4').tobytes()+n.astype('<f4').tobytes()+ids.astype('u1').tobytes()+w.astype('<f4').tobytes()+tr.astype('<i4').tobytes())
        print(name,len(v),len(tr))
