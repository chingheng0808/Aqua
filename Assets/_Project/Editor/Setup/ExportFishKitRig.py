"""Blender -b --factory-startup -P 此檔；讀取既有 blend，不改動原模型。"""
from pathlib import Path
import json
import bpy
import numpy as np
ROOT=Path(__file__).resolve().parents[4]
source=ROOT/'fish-kit/making/myFish/正三角燈/model/harlequin_rasbora.blend'
out=ROOT/'Assets/_Project/Art/Models/Fish/HarlequinRasbora/HarlequinRasbora.motion.json'
bpy.ops.wm.open_mainfile(filepath=str(source))
me=bpy.data.objects['harlequin_rasbora'].data
pos=np.array([v.co[:] for v in me.vertices]); normal=np.array([v.normal[:] for v in me.vertices])
fin=np.array([d.vector[:] for d in me.attributes['_FIN'].data]); piv=np.array([d.vector[:] for d in me.attributes['_PIV'].data])
part=np.rint(fin[:,0]).astype(int); weights=fin[:,1].copy()
parent=list(range(len(pos)))
def root(i):
    while parent[i]!=i: parent[i]=parent[parent[i]];i=parent[i]
    return i
for face in me.polygons:
    inds=list(face.vertices)
    for i in inds[1:]:
        if part[i]==part[inds[0]]:parent[root(i)]=root(inds[0])
groups={}
for i,p in enumerate(part):
    if p:groups.setdefault(root(i),[]).append(i)
body=pos[part==0];xs=np.unique(body[:,0]);top=np.array([body[body[:,0]==x,2].max() for x in xs]);bottom=np.array([body[body[:,0]==x,2].min() for x in xs])
mid=(top.max()+bottom.min())*.5;span=xs.max()-xs.min()
fh=np.zeros(len(pos));edge=np.zeros(len(pos));trail=np.zeros(len(pos));fid=np.zeros(len(pos))
for rank,inds in enumerate(sorted(groups.values(),key=lambda ids:-pos[ids,0].mean())):
    ids=np.array(inds);p=int(part[ids[0]]);v=pos[ids];x=v[:,0]
    trail[ids]=(x.max()-x)/max(np.ptp(x),1e-9)
    if p==1:
        tail=x.mean()<xs.min()+.05*span
        upper=v[:,2].mean()>mid
        if tail:
            part[ids]=3;d=np.maximum(0,xs.min()-x);fid[ids]=-1
        else:
            part[ids]=1 if upper else (5 if x.mean()>xs.min()+.45*span else 2)
            base=np.interp(x,xs,top if upper else bottom)
            d=np.maximum(0,(v[:,2]-base)*(1 if upper else -1))
            fh[ids]=d*(1 if upper else -1);fid[ids]=((rank+1)*.618034)%1
        edge[ids]=d/max(d.max(),1e-9);weights[ids]=edge[ids]
    elif p==4:
        edge[ids]=weights[ids];fid[ids]=.31 if v[:,1].mean()>0 else .77
    elif p==6:
        piv[ids]=v.mean(0)
# Blender (頭 +X、背 +Z、側向 Y) → Unity (頭 +Z、背 +Y、側向 X)。
center=(pos.max(0)+pos.min(0))*.5
conv=lambda v: np.asarray(v)[[1,2,0]]
verts=[];normals=[];uv=[];rig=[];pivot=[];flutter=[];tri=[];lookup={}
me.calc_loop_triangles()
for face in me.loop_triangles:
    for li in face.loops:
        i=me.loops[li].vertex_index;u=me.uv_layers[0].data[li].uv[:]
        key=(i,round(u[0],7),round(u[1],7))
        if key not in lookup:
            lookup[key]=len(verts)
            q=conv(pos[i]-center);n=conv(normal[i]);p=conv(piv[i]-center)
            verts.append(dict(zip(('x','y','z'),map(float,q))))
            normals.append(dict(zip(('x','y','z'),map(float,n))))
            uv.append(dict(x=float(u[0]),y=float(u[1])))
            rig.append(dict(x=float(part[i]),y=float(weights[i]),z=float(fh[i]),w=float(fid[i])))
            pivot.append(dict(x=float(p[0]),y=float(p[1]),z=float(p[2]),w=float(edge[i])))
            flutter.append(dict(x=float(trail[i]),y=float(fin[i,2])))
        tri.append(lookup[key])
data=dict(vertices=verts,normals=normals,uv=uv,triangles=tri,rig=rig,pivots=pivot,flutter=flutter)
out.write_text(json.dumps(data,separators=(',',':')))
print(json.dumps({'output':str(out),'vertices':len(verts),'triangles':len(tri)//3,'parts':{str(int(p)):int((part==p).sum()) for p in np.unique(part)} }))
