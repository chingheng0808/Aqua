"""Blender --background --factory-startup -P 此檔 -- PearlGourami|NeonTetra。
來源為已檢查的生成側面圖；模型、部位語意及 UV 均以可重跑幾何建立。
"""
import bpy, sys, math, json
from pathlib import Path
import numpy as np
from mathutils import Vector
from mathutils.geometry import tessellate_polygon

ROOT = Path(__file__).resolve().parents[3]
SPECIES = {
 'PearlGourami': dict(folder='珍珠馬甲', latin='Trichopodus leerii', length=.12,
  snout=174, tail=1695, depth=.30, eye=(309,346,43),
  body=[(174,310,345),(205,294,380),(300,248,450),(450,193,522),(600,162,563),
        (800,148,555),(1000,165,510),(1200,192,454),(1350,202,390),(1415,218,372)],
  fins=[('Dorsal',(1010,175),[(805,147),(1040,58),(1240,26),(1440,23),(1474,61),(1455,111),(1270,157),(1190,191)]),
        ('Anal',(900,511),[(489,533),(702,549),(1000,500),(1230,441),(1400,375),(1459,491),(1380,626),(1290,704),(1150,730),(920,695),(700,646),(550,594)]),
        ('Caudal',(1395,300),[(1386,217),(1530,194),(1650,180),(1696,218),(1680,274),(1628,340),(1686,452),(1680,501),(1630,521),(1510,463),(1400,382)])],
  pectoral=[(477,439),(588,400),(675,427),(632,494),(552,516),(490,484)],
  pelvic=None),
 'NeonTetra': dict(folder='霓虹燈', latin='Paracheirodon innesi', length=.035,
  snout=82, tail=2120, depth=.62, eye=(237,389,65),
  body=[(85,358,421),(140,323,460),(250,291,508),(400,255,546),(600,218,564),
        (850,196,565),(1050,200,550),(1250,238,519),(1450,269,467),(1610,290,432),(1755,291,428),(1790,301,417)],
  fins=[('Dorsal',(1120,221),[(1006,195),(1090,142),(1230,47),(1302,24),(1326,45),(1308,115),(1260,224)]),
        ('Dorsal',(1580,286),[(1537,275),(1567,247),(1606,241),(1635,260),(1639,286)]),
        ('Anal',(1320,501),[(1120,535),(1300,505),(1505,447),(1480,491),(1370,550),(1304,650),(1260,699),(1215,677)]),
        ('Caudal',(1775,360),[(1740,293),(1820,271),(1950,176),(2070,118),(2117,128),(2112,181),(2040,278),(1960,362),(2020,437),(2071,546),(2059,606),(2013,612),(1890,526),(1785,441),(1739,428)])],
  pectoral=[(430,500),(526,476),(611,484),(670,514),(612,543),(500,550),(435,531)],
  pelvic=[(831,559),(927,552),(987,585),(1009,635),(984,657),(927,642)])
}

def build(key):
 c=SPECIES[key]; out=ROOT/'fish-kit/making/myFish'/c['folder']/'model'; out.mkdir(exist_ok=True)
 bpy.ops.wm.read_factory_settings(use_empty=True)
 tex=bpy.data.images.load(str(out/(key+'_Albedo.png'))); W,H=tex.size
 S=c['length']/(c['tail']-c['snout']); X0=(c['tail']+c['snout'])/2
 b=np.array(c['body'],float); Z0=float(np.mean((b[:,1]+b[:,2])/2)); objects=[]
 mat=bpy.data.materials.new(key); mat.use_nodes=True; mat.use_backface_culling=False
 bs=mat.node_tree.nodes.get('Principled BSDF'); bs.inputs['Roughness'].default_value=.48
 tn=mat.node_tree.nodes.new('ShaderNodeTexImage'); tn.image=tex
 mat.node_tree.links.new(tn.outputs['Color'],bs.inputs['Base Color']); mat.node_tree.links.new(tn.outputs['Alpha'],bs.inputs['Alpha'])
 def pos(px,py,side=0): return (side*S,(X0-px)*S,(Z0-py)*S)
 def uv(px,py): return (px/W,1-py/H)
 def edges(px): return np.interp(px,b[:,0],b[:,1]),np.interp(px,b[:,0],b[:,2])
 def hw(px):
  top,bot=edges(px); t=(px-b[0,0])/(b[-1,0]-b[0,0])
  return (bot-top)*.5*c['depth']*(.33+.67*min(1,t/.09))*(1-.94*max(0,(t-.82)/.18))
 def surface(px,py):
  top,bot=edges(px); f=(py-(top+bot)*.5)/max((bot-top)*.5,1)
  return hw(px)*math.sqrt(max(0,1-f*f))
 def mesh(name,verts,faces,uvs,weights,root=None):
  me=bpy.data.meshes.new(key+'_'+name); me.from_pydata(verts,[],faces); me.update()
  ob=bpy.data.objects.new(key+'_'+name,me); bpy.context.collection.objects.link(ob); objects.append(ob)
  layer=me.uv_layers.new(name='Albedo')
  for poly in me.polygons:
   poly.use_smooth=True
   for li in poly.loop_indices: layer.data[li].uv=uvs[me.loops[li].vertex_index]
  group=ob.vertex_groups.new(name=name); group.add(list(range(len(verts))),1,'REPLACE')
  wg=ob.vertex_groups.new(name='MotionWeight')
  for i,w in enumerate(weights): wg.add([i],float(max(0,min(1,w))),'REPLACE')
  me.materials.append(mat)
  if root is not None and bpy.data.objects.get('Pivot_'+name) is None:
   empty=bpy.data.objects.new('Pivot_'+name,None); bpy.context.collection.objects.link(empty); empty.location=root
  return ob
 # 環狀魚身是封閉橢圓截面，保留側扁程度，兩側各投射一次實際側面紋理。
 verts=[];uvs=[];faces=[]; N,R=(48,24) if key=='PearlGourami' else (40,20)
 for i in range(N+1):
  px=np.interp(i/N,[0,1],[b[0,0],b[-1,0]]); top,bot=edges(px)
  for j in range(R):
   a=2*math.pi*j/R; py=(top+bot)*.5+(bot-top)*.498*math.sin(a)
   verts.append(pos(px,py,hw(px)*math.cos(a))); uvs.append(uv(px,py))
 for i in range(N):
  for j in range(R): faces.append((i*R+j,i*R+(j+1)%R,(i+1)*R+(j+1)%R,(i+1)*R+j))
 faces.extend([tuple(reversed(range(R))),tuple(N*R+j for j in range(R))])
 mesh('Body',verts,faces,uvs,[0]*len(verts))
 def fan(name,root,poly,side=0,paired=False):
  # 先對輪廓三角化再細分；避免扇心落在長鰭輪廓外造成重疊與零法線。
  outline=[Vector((x,y,0)) for x,y in poly]
  triangles=tessellate_polygon([outline])
  vs=[];us=[];ws=[];fs=[]; n=5
  span=max(math.dist(root,p) for p in poly)
  for tri in triangles:
   if isinstance(tri[0],int):tri=[outline[index] for index in tri]
   lookup={}
   for i in range(n+1):
    for j in range(n+1-i):
     p=tri[0]+(tri[1]-tri[0])*i/n+(tri[2]-tri[0])*j/n; x,y=p.x,p.y
     lateral=side*(surface(root[0],root[1])+.7+max(0,x-root[0])*.28) if paired else side
     lookup[i,j]=len(vs);vs.append(pos(x,y,lateral));us.append(uv(x,y))
     if name in ('Dorsal','Anal'):
      top,bot=edges(x); d=max(0,top-y) if name=='Dorsal' else max(0,y-bot)
      ws.append(min(1,d/max(20,span*.35)))
     else:ws.append(min(1,math.dist(root,(x,y))/max(1,span)))
   for i in range(n):
    for j in range(n-i):
     fs.append((lookup[i,j],lookup[i+1,j],lookup[i,j+1]))
     if j<n-i-1:fs.append((lookup[i+1,j],lookup[i+1,j+1],lookup[i,j+1]))
  pivot=pos(*root,side*(surface(*root)+.7) if paired else side)
  return mesh(name,vs,fs,us,ws,pivot)
 for name,root,poly in c['fins']: fan(name,root,poly)
 for side,suffix in [(-1,'Left'),(1,'Right')]:
  p=c['pectoral']; fan('Pectoral'+suffix,p[0],p,side,True)
  if c['pelvic']:
   p=c['pelvic']; fan('Pelvic'+suffix,p[0],p,side*.6,True)
  # 眼球為低面數穹頂，紋理對準原圖眼圈，不放大眼睛。
  ex,ey,rad=c['eye']; vs=[];us=[];fs=[]; NN=24; RR=7; depth=surface(ex,ey)
  for r in range(RR+1):
   t=r/RR
   for j in range(NN):
    a=2*math.pi*j/NN; px=ex+rad*t*math.cos(a);py=ey+rad*t*math.sin(a)
    vs.append(pos(px,py,side*(surface(px,py)+rad*.23*math.sqrt(max(0,1-t*t)))));us.append(uv(px,py))
  for r in range(RR):
   for j in range(NN): fs.append((r*NN+j,r*NN+(j+1)%NN,(r+1)*NN+(j+1)%NN,(r+1)*NN+j))
  mesh('Eye'+suffix,vs,fs,us,[1]*len(vs),pos(ex,ey,side*depth))
  if key=='PearlGourami':
   # 腹鰭觸鬚以實心細管建立，遠景不依賴透明圖的單像素線。
   vs=[];us=[];fs=[];ws=[];steps=40;sides=6; root=pos(468,550,side*30)
   for i in range(steps+1):
    t=i/steps; px=468+1000*t; py=550+245*(1-math.exp(-4*t))-25*t*t
    center=Vector(pos(px,py,side*(30+45*math.sin(t*math.pi))))
    radius=(.00023*(1-t)+.000045*t)
    for j in range(sides):
     a=2*math.pi*j/sides;vs.append(tuple(center+Vector((math.cos(a)*radius,0,math.sin(a)*radius))));us.append(uv(458,490));ws.append(t)
   for i in range(steps):
    for j in range(sides):fs.append((i*sides+j,i*sides+(j+1)%sides,(i+1)*sides+(j+1)%sides,(i+1)*sides+j))
   mesh('Pelvic'+suffix,vs,fs,us,ws,root)
 # 統一法線；獨立鰭片為雙面，魚身封閉法線朝外。
 for ob in objects:
  bpy.context.view_layer.objects.active=ob; ob.select_set(True);bpy.ops.object.mode_set(mode='EDIT');bpy.ops.mesh.select_all(action='SELECT');bpy.ops.mesh.remove_doubles(threshold=.00000001);bpy.ops.mesh.normals_make_consistent(inside=False);bpy.ops.object.mode_set(mode='OBJECT');ob.select_set(False)
 scene=bpy.context.scene; scene.unit_settings.system='METRIC';scene.unit_settings.scale_length=1
 for ob in objects: ob.select_set(True)
 bpy.context.view_layer.objects.active=objects[0]
 bpy.ops.export_scene.fbx(filepath=str(out/(key+'.fbx')),use_selection=True,object_types={'MESH','EMPTY'},axis_forward='-Z',axis_up='Y',bake_anim=False,add_leaf_bones=False,path_mode='RELATIVE')
 bpy.ops.export_scene.gltf(filepath=str(out/(key+'.glb')),export_format='GLB',use_selection=True,export_animations=False,export_skins=False,export_image_format='AUTO')
 tex.pack();tex.filepath='//'+key+'_Albedo.png'
 bpy.context.preferences.filepaths.save_version=0
 bpy.ops.wm.save_as_mainfile(filepath=str(out/(key+'.blend')))
 sys.path.insert(0,str(ROOT/'Assets/_Project/Editor/Setup'))
 from ExportFishMotion import export_motion
 d=export_motion(str(out/(key+'.motion.json')),c['length'])
 pts=np.array([list(v.values()) for v in d['vertices']]); parts=[int(v['x']) for v in d['rig']]
 stats=dict(species=c['latin'],length_m=c['length'],bounds_m=np.ptp(pts,axis=0).tolist(),vertices=len(pts),triangles=len(d['triangles'])//3,parts={str(p):parts.count(p) for p in sorted(set(parts))},texture_px=[W,H],shader='Aquarium/Fish Swim',animation='shared procedural FishAnimation; no baked clips')
 (out/'model_stats.json').write_text(json.dumps(stats,ensure_ascii=False,indent=2)); print('MODEL_STATS '+json.dumps(stats))

if __name__=='__main__':build(sys.argv[sys.argv.index('--')+1])
