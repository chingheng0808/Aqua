"""blender -b --factory-startup -P 此檔 -- SOURCE.json OUTPUT.json；UV與鰭遮罩隨簡化轉移。"""
import bpy,json,sys
from mathutils import Vector
from pathlib import Path
args=sys.argv[sys.argv.index('--')+1:];data=json.loads(Path(args[0]).read_text())
bpy.ops.object.select_all(action='SELECT');bpy.ops.object.delete(use_global=False)
signSum=0
for i in range(0,min(3000,len(data['triangles'])),3):
 a,b,c=[Vector(tuple(data['vertices'][data['triangles'][j]][k]for k in ('x','y','z')))for j in range(i,i+3)]
 n=Vector(tuple(data['normals'][data['triangles'][i]][k]for k in ('x','y','z')))
 signSum+=(b-a).cross(c-a).dot(n)
normalSign=1 if signSum>=0 else -1
result={'levels':[]}
for ratio in (.22,.08):
 m=bpy.data.meshes.new('FishLOD');m.from_pydata([tuple(v[k] for k in ('x','y','z'))for v in data['vertices']],[],[data['triangles'][i:i+3]for i in range(0,len(data['triangles']),3)]);m.update()
 o=bpy.data.objects.new('FishLOD',m);bpy.context.collection.objects.link(o);bpy.context.view_layer.objects.active=o;o.select_set(True)
 uv=m.uv_layers.new()
 for loop in m.loops:
  p=data['uv'][loop.vertex_index];uv.data[loop.index].uv=(p['x'],p['y'])
 g=o.vertex_groups.new(name='Fin')
 for i,p in enumerate(data['mask']):
  if p['x']>0:g.add([i],p['x'],'REPLACE')
 for p in m.polygons:p.use_smooth=True
 d=o.modifiers.new('Screen size LOD','DECIMATE');d.ratio=ratio
 ev=o.evaluated_get(bpy.context.evaluated_depsgraph_get());me=ev.to_mesh();me.calc_loop_triangles()
 output={'vertices':[],'normals':[],'uv':[],'mask':[],'triangles':[]};lookup={}
 for tri in me.loop_triangles:
  for li in tri.loops:
   loop=me.loops[li];i=loop.vertex_index;p=me.uv_layers.active.data[li].uv
   key=(i,round(p.x,7),round(p.y,7))
   if key not in lookup:
    lookup[key]=len(output['vertices']);v=me.vertices[i]
    output['vertices'].append(dict(zip(('x','y','z'),v.co)));output['normals'].append(dict(zip(('x','y','z'),v.normal*normalSign)))
    output['uv'].append(dict(x=p.x,y=p.y));output['mask'].append(dict(x=next((w.weight for w in v.groups if w.group==g.index),0),y=0))
   output['triangles'].append(lookup[key])
 result['levels'].append(output);print('LOD',ratio,len(output['vertices']),len(output['triangles'])//3)
 ev.to_mesh_clear();bpy.data.objects.remove(o,do_unlink=True)
Path(args[1]).write_text(json.dumps(result,separators=(',',':')))
