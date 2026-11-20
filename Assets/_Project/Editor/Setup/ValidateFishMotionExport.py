"""Blender -b --factory-startup -P 此檔；驗證零權重、半權重、鏡像與多材質拒絕。"""
import bpy,sys,tempfile
from pathlib import Path
from mathutils import Vector
sys.path.insert(0,str(Path(__file__).parent))
from ExportFishMotion import export_motion
bpy.ops.object.select_all(action='SELECT');bpy.ops.object.delete(use_global=False)
def mesh(name,verts,part):
    m=bpy.data.meshes.new(name);m.from_pydata(verts,[],[(0,1,2)]);m.update()
    m.uv_layers.new();o=bpy.data.objects.new(name,m);bpy.context.scene.collection.objects.link(o)
    o.vertex_groups.new(name=part).add([0,1,2],1,'REPLACE');return o
body=mesh('Body',[(0,0,0),(.1,0,0),(0,1,0)],'Body')
fin=mesh('Fin',[(0,.4,.1),(0,.5,.2),(0,.6,.1)],'Dorsal')
w=fin.vertex_groups.new(name='MotionWeight')
for i,value in enumerate([0,.5,1]):w.add([i],value,'REPLACE')
pivot=bpy.data.objects.new('Pivot_Dorsal',None);bpy.context.scene.collection.objects.link(pivot)
out=Path(tempfile.gettempdir())/'fish_motion_fixture.json'
for mirrored in [False,True]:
    body.scale.x=-1 if mirrored else 1
    data=export_motion(out,.06)
    rows=[(r,p) for r,p in zip(data['rig'],data['pivots'])if r['x']==1]
    assert any(r['y']==0 and r['z']==0 and p['w']==0 for r,p in rows),'零權重根部仍會形變'
    assert any(abs(r['z']-.006)<1e-6 for r,p in rows),'半權重未套用到收折'
    v=[Vector((p['x'],p['y'],p['z']))for p in data['vertices']]
    n=[Vector((p['x'],p['y'],p['z']))for p in data['normals']]
    for i in range(0,len(data['triangles']),3):
        a,b,c=data['triangles'][i:i+3]
        assert (v[b]-v[a]).cross(v[c]-v[a]).dot(n[a])>0,'繞序與法線不一致'
body.data.materials.append(bpy.data.materials.new('A'));fin.data.materials.append(bpy.data.materials.new('B'))
try:export_motion(out,.06)
except ValueError:pass
else:raise AssertionError('多材質未拒絕')
print('FISH_EXPORT_VALIDATION PASS: root/half weight, mirrored winding, multi-material rejection')
