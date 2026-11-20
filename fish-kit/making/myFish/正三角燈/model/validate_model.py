"""Blender -b --factory-startup -P validate_model.py：重匯入檢查交付檔。"""
from pathlib import Path
import json, struct
import bpy
from mathutils import Vector
import numpy as np
HERE=Path(__file__).resolve().parent
SID='harlequin_rasbora'
result={}
for ext in ('blend','glb','fbx'):
    path=HERE/(SID+'.'+ext)
    assert path.is_file() and path.stat().st_size>1000, str(path)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    if ext=='blend': bpy.ops.wm.open_mainfile(filepath=str(path))
    elif ext=='glb': bpy.ops.import_scene.gltf(filepath=str(path))
    else: bpy.ops.import_scene.fbx(filepath=str(path))
    objects=[o for o in bpy.context.scene.objects if o.type=='MESH']
    assert objects
    verts=np.array([tuple(o.matrix_world @ v.co) for o in objects for v in o.data.vertices])
    dims=np.ptp(verts,axis=0)
    assert np.all(np.isfinite(verts))
    assert abs(float(max(dims))-.04)<.00001, (ext,dims)
    assert min(dims)>.002, (ext,dims)
    tris=0
    for ob in objects:
        assert ob.data.uv_layers
        assert ob.data.materials
        ob.data.calc_loop_triangles();tris+=len(ob.data.loop_triangles)
    images=[im for im in bpy.data.images if im.type=='IMAGE' and im.size[0]>0]
    assert images, (ext,'missing texture')
    a=np.array(images[0].pixels[:],dtype=np.float32).reshape(-1,4)[:,3]
    assert a.min()<.01 and a.max()>.99
    result[ext]={'pass':True,'dimensions_m':dims.tolist(),'triangles':tris,
        'vertices':len(verts),'images':[{'name':im.name,'size':list(im.size),'packed':im.packed_file is not None} for im in images],
        'alpha_range':[float(a.min()),float(a.max())]}
# glTF 以內嵌 PNG 傳送，不要求 WebP extension。
raw=(HERE/(SID+'.glb')).read_bytes()
jslen,kind=struct.unpack_from('<II',raw,12)
gltf=json.loads(raw[20:20+jslen])
assert all(x.get('mimeType')=='image/png' for x in gltf.get('images',[]))
assert not gltf.get('animations')
result['glb']['image_mime_types']=[x['mimeType'] for x in gltf['images']]
(HERE/'validation.json').write_text(json.dumps(result,ensure_ascii=False,indent=2))
print('VALIDATION_PASS '+json.dumps(result))
