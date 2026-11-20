"""孔雀魚舊骨架的部位轉接；只在記憶體標記，不回存原始檔。"""
from pathlib import Path
import bpy,sys
ROOT=Path(__file__).resolve().parents[4]
sys.path.insert(0,str(Path(__file__).parent))
from ExportFishMotion import export_motion
bpy.ops.wm.open_mainfile(filepath=str(ROOT/'ArtSource/Guppy/Guppy.blend'))
arm=bpy.data.objects['Armature'];arm.data.pose_position='REST'
def num(name):return 0 if name=='Bone' else int(name.split('.')[1])
def part(n):
    if 4<=n<=13:return 'Caudal'
    if 14<=n<=17:return 'Anal'
    if 18<=n<=23:return 'Dorsal'
    if n in (31,33,35,37,40,42):return 'PectoralLeft'
    if n>=31:return 'PectoralRight'
    return 'Body'
for obj in [o for o in bpy.data.objects if o.type=='MESH']:
    original={g.index:part(num(g.name)) for g in obj.vertex_groups if g.name.startswith('Bone')}
    groups={p:obj.vertex_groups.new(name=p)for p in set(original.values())}
    for v in obj.data.vertices:
        weights={}
        for g in list(v.groups):
            if g.group in original:weights[original[g.group]]=weights.get(original[g.group],0)+g.weight
        # 每個頂點指定單一語意部位；既有權重用於辨識分界。
        name=max(weights,key=weights.get)if weights else 'Body'
        if name not in groups:groups[name]=obj.vertex_groups.new(name=name)
        groups[name].add([v.index],1,'REPLACE')
# 依魚身距離建立鰭根活動遮罩，保留舊模型既有頂點位置。
for obj in [o for o in bpy.data.objects if o.type=='MESH']:
    body=obj.vertex_groups.get('Body')
    bodypoints=[obj.matrix_world@v.co for v in obj.data.vertices if body and any(g.group==body.index and g.weight>.5 for g in v.groups)]
    motion=obj.vertex_groups.new(name='MotionWeight')
    median={g.index for g in obj.vertex_groups if g.name in ('Dorsal','Anal')}
    for v in obj.data.vertices:
        w=1.0
        if bodypoints and any(g.group in median and g.weight>.5 for g in v.groups):
            p=obj.matrix_world@v.co
            distance=min((p-b).length for b in bodypoints)
            w=max(0,min(1,(distance-.08)/.45))
        motion.add([v.index],w,'REPLACE')
for name,bone in [('Caudal','Bone.003'),('Anal','Bone.014'),('Dorsal','Bone.018'),('PectoralLeft','Bone.033'),('PectoralRight','Bone.034')]:
    o=bpy.data.objects.new('Pivot_'+name,None);bpy.context.scene.collection.objects.link(o)
    o.location=arm.matrix_world@arm.data.bones[bone].head_local
export_motion(ROOT/'Assets/_Project/Art/Models/Fish/GuppyRigged/Guppy.motion.json',.06)
