"""Blender -b --factory-startup -P build_model.py；只寫入此模型目錄。"""
from pathlib import Path
import sys, json, math, shutil
import bpy
from mathutils import Vector
import numpy as np

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parents[2] / 'scripts' / 'fishgen'))
import fishgen as fg
SID = 'harlequin_rasbora'
WORK = HERE / 'work'
(WORK / 'scripts/fishgen/logs').mkdir(parents=True, exist_ok=True)
fg.ROOT = str(WORK) + '/'
fg.REF = str(HERE) + '/'
fg.OUT = str(HERE) + '/'
fg.LOD_PARAMS = (56, 40, 22, 24, 12)
fg.SPECIES[SID] = dict(name='正三角燈 / Harlequin rasbora', length=0.04, width=0.36,
    tight_body=True, tail_thin=0.85, tail_overlap=8,
    swim=dict(lam=1.0, freq=3.0, amp=0.65, env=[0.015,-0.07,0.16]))
fg.make(SID)
fish = bpy.data.objects[SID]
# 原套件以較大型魚為主；將胸鰭固定 1.5 mm 偏移縮至此魚比例的 0.2 mm。
fin = fish.data.attributes.get('_FIN')
if fin:
    for v, a in zip(fish.data.vertices, fin.data):
        if a.vector.x > 3.5:
            v.co.y -= math.copysign(0.0013, v.co.y)
# 統一精確全長；身體與魚鰭同時縮放。
coords = np.array([v.co[:] for v in fish.data.vertices])
scale = 0.04 / np.ptp(coords[:,0])
for v in fish.data.vertices:
    v.co *= scale
# 魚鰭保持雙面；兩側眼球由魚體輪廓建立。
mat = fish.data.materials[0]
mat.surface_render_method = 'DITHERED'
mat.use_backface_culling = False
bsdf = next(n for n in mat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
bsdf.inputs['Roughness'].default_value = 0.5
bsdf.inputs['Specular IOR Level'].default_value = 0.3
atlas = next(n.image for n in mat.node_tree.nodes if n.type == 'TEX_IMAGE')
atlas.filepath_raw = str(HERE / (SID + '_BaseColor.png'))
atlas.file_format = 'PNG'
atlas.save()
atlas.filepath = str(HERE / (SID + '_BaseColor.png'))
fish['species'] = 'Trigonostigma heteromorpha'
fish['total_length_m'] = 0.04
fish['animation_note'] = 'Static mesh; _FIN/_PIV for fish-kit shaders. Unity FishMotor integration required.'
bpy.context.scene.unit_settings.system = 'METRIC'
bpy.context.scene.unit_settings.scale_length = 1.0
bpy.ops.object.select_all(action='DESELECT')
fish.select_set(True)
bpy.context.view_layer.objects.active = fish
# PNG 內嵌 GLB，避免需額外支援 WebP extension。
bpy.ops.export_scene.gltf(filepath=str(HERE/(SID+'.glb')), export_format='GLB',
    use_selection=True, export_animations=False, export_skins=False,
    export_image_format='AUTO', export_attributes=True, export_extras=True)
bpy.ops.export_scene.fbx(filepath=str(HERE/(SID+'.fbx')), use_selection=True,
    object_types={'MESH'}, global_scale=1.0, apply_unit_scale=True,
    axis_forward='-Z', axis_up='Y', bake_anim=False, use_mesh_modifiers=True,
    path_mode='COPY', embed_textures=False, add_leaf_bones=False)
# 測量資料作為驗收依據。
fish.data.calc_loop_triangles()
coords = np.array([v.co[:] for v in fish.data.vertices])
stats = dict(species='Trigonostigma heteromorpha', length_m=float(np.ptp(coords[:,0])),
    width_m=float(np.ptp(coords[:,1])), height_m=float(np.ptp(coords[:,2])),
    vertices=len(fish.data.vertices), triangles=len(fish.data.loop_triangles),
    uv_layers=len(fish.data.uv_layers), materials=len(fish.data.materials),
    atlas_px=list(atlas.size), native_axes='head +X, back +Z',
    animation_clips=0)
(HERE/'model_stats.json').write_text(json.dumps(stats,ensure_ascii=False,indent=2))
shutil.copy2(WORK/'scripts/fishgen/logs'/f'{SID}_analysis.png', HERE/'analysis.png')
# 僅用於預覽的燈光與攝影機，不納入模型匯出。
scene=bpy.context.scene
scene.render.engine='CYCLES'
scene.cycles.samples=32
scene.cycles.use_denoising=True
scene.render.resolution_x=1400
scene.render.resolution_y=850
scene.render.resolution_percentage=100
scene.render.image_settings.file_format='PNG'
scene.use_nodes=True
scene.view_settings.view_transform='AgX'
scene.view_settings.look='AgX - Medium High Contrast'
world=bpy.data.worlds.new('Studio')
world.use_nodes=True
world.node_tree.nodes['Background'].inputs[0].default_value=(0.075,0.095,0.13,1)
world.node_tree.nodes['Background'].inputs[1].default_value=0.6
scene.world=world

def area(name,loc,power,size):
    data=bpy.data.lights.new(name,'AREA'); data.energy=power; data.shape='DISK'; data.size=size
    ob=bpy.data.objects.new(name,data); scene.collection.objects.link(ob); ob.location=loc
    ob.rotation_euler=(-ob.location).to_track_quat('-Z','Y').to_euler()
area('Key',(.025,-.04,.045),0.12,.06)
area('Fill',(-.03,-.02,.01),0.045,.05)
area('Rim',(0,.03,.03),0.1,.04)
camdata=bpy.data.cameras.new('PreviewCamera'); cam=bpy.data.objects.new('PreviewCamera',camdata)
scene.collection.objects.link(cam); scene.camera=cam; camdata.type='ORTHO'; camdata.ortho_scale=.049
camdata.clip_start=.0001; camdata.clip_end=10
# 攝影機 local X 朝模型 -X，對應魚頭朝左的側面預覽。
views={'preview_side':(0,-.09,.001),'preview_threequarter':(.04,-.085,.022), 'preview_front':(.09,-.002,.004)}
for name,location in views.items():
    cam.location=location
    cam.rotation_euler=(Vector((0,0,0))-cam.location).to_track_quat('-Z','Y').to_euler()
    scene.render.filepath=str(HERE/(name+'.png'))
    bpy.ops.render.render(write_still=True)
cam.location=views['preview_threequarter']
cam.rotation_euler=(-cam.location).to_track_quat('-Z','Y').to_euler()
bpy.ops.object.select_all(action='DESELECT'); fish.select_set(True); bpy.context.view_layer.objects.active=fish
# 將圖集封裝進 blend，原始 PNG 也保持獨立供 Unity 使用。
atlas.pack()
atlas.filepath = '//' + SID + '_BaseColor.png'
bpy.ops.wm.save_as_mainfile(filepath=str(HERE/(SID+'.blend')))
print('MODEL_STATS '+json.dumps(stats))
