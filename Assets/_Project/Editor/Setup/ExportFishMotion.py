"""共用模型資料匯出。Blender -b MODEL.blend -P 此檔 -- OUTPUT.motion.json [全長公尺]
頭 +Y、背 +Z、左右 X；以頂點群組標部位，以 Pivot_<群組名> empty 標根部。
"""
import sys,json,math
from pathlib import Path
import bpy
from mathutils import Vector
PARTS={'Body':0,'Dorsal':1,'Anal':2,'Caudal':3,'PectoralLeft':4,'PectoralRight':4,'PelvicLeft':5,'PelvicRight':5,'EyeLeft':6,'EyeRight':6}

def export_motion(output,length=0.06):
    if not math.isfinite(length) or length<=0: raise ValueError("全長必須是正的公尺值")
    scene=bpy.context.scene
    for o in scene.objects:
        if o.type=='ARMATURE': o.data.pose_position='REST'
    bpy.context.view_layer.update()
    objects=[o for o in scene.objects if o.type=='MESH' and any(g.name in PARTS for g in o.vertex_groups)]
    if not objects: raise ValueError('找不到標準部位頂點群組')
    materials={slot.material for o in objects for slot in o.material_slots if slot.material is not None}
    if len(materials)>1: raise ValueError('共用動作匯入使用單一材質；請先將貼圖烘焙為同一圖集')
    dep=bpy.context.evaluated_depsgraph_get();records=[];allpoints=[]
    for obj in objects:
        ev=obj.evaluated_get(dep);me=ev.to_mesh();me.calc_loop_triangles()
        groups={g.index:g.name for g in obj.vertex_groups}
        infos=[]
        for v in me.vertices:
            matches=[(g.weight,groups[g.group]) for g in v.groups if groups.get(g.group) in PARTS and g.weight>0]
            if not matches: raise ValueError(f'{obj.name} 頂點 {v.index} 未標記部位')
            weight,name=max(matches)
            # 部位群組決定語意；MotionWeight 可獨立把鰭根固定為零。
            mw=next((g for g in obj.vertex_groups if g.name=='MotionWeight'),None)
            if mw is not None:
                weight=next((g.weight for g in v.groups if g.group==mw.index),0.0)
            p=ev.matrix_world@v.co
            pivot=bpy.data.objects.get('Pivot_'+name)
            if PARTS[name]!=0 and pivot is None: raise ValueError('缺少 Pivot_'+name)
            root=pivot.matrix_world.translation.copy() if pivot else Vector((0,0,0))
            infos.append((p, (ev.matrix_world.to_3x3().inverted().transposed()@v.normal).normalized(), name, weight, root))
            allpoints.append(p)
        faces=[]
        if not me.uv_layers: raise ValueError(obj.name+' 缺少 UV')
        for tri in me.loop_triangles:
            loops=list(tri.loops)
            if ev.matrix_world.to_3x3().determinant()>0: loops.reverse()
            faces.append([(me.loops[li].vertex_index,tuple(me.uv_layers.active.data[li].uv)) for li in loops])
        records.append((infos,faces));ev.to_mesh_clear()
    low=Vector(tuple(min(p[i] for p in allpoints)for i in range(3)));high=Vector(tuple(max(p[i] for p in allpoints)for i in range(3)))
    if high.y-low.y<1e-8: raise ValueError("魚身必須沿 Blender Y 軸，且具有非零長度")
    center=(low+high)*.5;scale=length/(high.y-low.y)
    def xyz(v): return dict(x=float(v.x),y=float(v.z),z=float(v.y))
    data=dict(schemaVersion=1,vertices=[],normals=[],uv=[],rig=[],pivots=[],flutter=[],triangles=[])
    for infos,faces in records:
        lookup={}
        extents={name:max((p-root).length for p,n,k,w,root in infos if k==name) for name in set(i[2]for i in infos)}
        for face in faces:
            for index,uv in face: # 已依物件鏡像與座標轉換修正繞序。
                key=(index,uv)
                if key not in lookup:
                    lookup[key]=len(data['vertices']);p,n,name,w,root=infos[index];part=PARTS[name]
                    distance=(p-root).length/max(extents[name],1e-8)
                    edge=min(1,max(0,distance))*w if part else 0
                    # 正中鰭以高度保留根部；成對鰭以完整 pivot 旋轉。
                    height=(p.z-root.z)*scale*w if part in (1,2,5) else 0
                    data['vertices'].append(xyz((p-center)*scale));data['normals'].append(xyz(n))
                    data['uv'].append(dict(x=uv[0],y=uv[1]))
                    data['rig'].append(dict(x=part,y=edge,z=height,w=-1 if part==3 else list(PARTS).index(name)*.137))
                    data['pivots'].append(dict(**xyz((root-center)*scale),w=edge))
                    data['flutter'].append(dict(x=edge,y=0))
                data['triangles'].append(lookup[key])
    Path(output).parent.mkdir(parents=True,exist_ok=True)
    Path(output).write_text(json.dumps(data,separators=(',',':')))
    print('FISH_MOTION',len(data['vertices']),'vertices',len(data['triangles'])//3,'triangles',sorted(set(r['x']for r in data['rig'])))
    return data

if __name__=='__main__':
    args=sys.argv[sys.argv.index('--')+1:]
    export_motion(args[0],float(args[1])if len(args)>1 else .06)
