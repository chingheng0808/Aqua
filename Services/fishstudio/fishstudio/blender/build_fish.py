"""Blender 建模驅動：blender -b --factory-startup -P build_fish.py -- <job.json>

由 fish-kit fishgen.py 依兩張標準側面圖（<sid>.png 展鰭、<sid>_nofins.png 去鰭）與選用的 <sid>_pect.json、<sid>_eye.json 建模，
輸出遊戲匯入包所需檔案到 outDir；中間檔與 .blend 留在 workDir。fish-kit 原始碼不修改，只在執行期注入路徑與物種設定。
job.json：sid, fishgenDir, refDir, workDir, outDir, stem, lengthM, scientificName, species（fishgen SPECIES 項目）, previews
結束時印出一行 FISHSTUDIO_RESULT <json>；失敗印 FISHSTUDIO_ERROR <訊息> 並以非零結束。
"""

import json
import math
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Vector


def load_job():
    args = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    if len(args) != 1:
        raise SystemExit("用法：blender -b --factory-startup -P build_fish.py -- job.json")
    return json.loads(Path(args[0]).read_text(encoding="utf-8"))


def fin_offset_fix(obj, length):
    """fishgen 把胸鰭板固定外推 1.5 mm（為 20 cm 以上的魚設計）；小魚改為體長的 0.5%，只動胸鰭（part 4）。"""
    excess = 0.0015 - min(0.0015, 0.005 * length)
    attr = obj.data.attributes.get("_FIN")
    if not attr or excess <= 0:
        return 0
    moved = 0
    for vertex, value in zip(obj.data.vertices, attr.data, strict=False):
        if 3.5 < value.vector.x < 4.5:
            vertex.co.y -= math.copysign(excess, vertex.co.y)
            moved += 1
    return moved


def motion_from_mesh(me):
    """與 Assets/_Project/Editor/Setup/ExportFishKitRig.py 相同的部位分類與座標轉換（Blender 頭 +X、背 +Z → Unity 頭 +Z、背 +Y）。"""
    pos = np.array([v.co[:] for v in me.vertices])
    normal = np.array([v.normal[:] for v in me.vertices])
    fin = np.array([d.vector[:] for d in me.attributes["_FIN"].data])
    piv = np.array([d.vector[:] for d in me.attributes["_PIV"].data])
    part = np.rint(fin[:, 0]).astype(int)
    weights = fin[:, 1].copy()
    parent = list(range(len(pos)))

    def root(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    for face in me.polygons:
        inds = list(face.vertices)
        for i in inds[1:]:
            if part[i] == part[inds[0]]:
                parent[root(i)] = root(inds[0])
    groups = {}
    for i, p in enumerate(part):
        if p:
            groups.setdefault(root(i), []).append(i)
    body = pos[part == 0]
    xs = np.unique(body[:, 0])
    top = np.array([body[body[:, 0] == x, 2].max() for x in xs])
    bottom = np.array([body[body[:, 0] == x, 2].min() for x in xs])
    mid = (top.max() + bottom.min()) * 0.5
    span = xs.max() - xs.min()
    fh = np.zeros(len(pos))
    edge = np.zeros(len(pos))
    trail = np.zeros(len(pos))
    fid = np.zeros(len(pos))
    for rank, inds in enumerate(sorted(groups.values(), key=lambda ids: -pos[ids, 0].mean())):
        ids = np.array(inds)
        p = int(part[ids[0]])
        v = pos[ids]
        x = v[:, 0]
        trail[ids] = (x.max() - x) / max(np.ptp(x), 1e-9)
        if p == 1:
            tail = x.mean() < xs.min() + 0.05 * span
            upper = v[:, 2].mean() > mid
            if tail:
                part[ids] = 3
                d = np.maximum(0, xs.min() - x)
                fid[ids] = -1
            else:
                part[ids] = 1 if upper else (5 if x.mean() > xs.min() + 0.45 * span else 2)
                base = np.interp(x, xs, top if upper else bottom)
                d = np.maximum(0, (v[:, 2] - base) * (1 if upper else -1))
                fh[ids] = d * (1 if upper else -1)
                fid[ids] = ((rank + 1) * 0.618034) % 1
            edge[ids] = d / max(d.max(), 1e-9)
            weights[ids] = edge[ids]
        elif p == 4:
            edge[ids] = weights[ids]
            fid[ids] = 0.31 if v[:, 1].mean() > 0 else 0.77
        elif p == 6:
            piv[ids] = v.mean(0)
    center = (pos.max(0) + pos.min(0)) * 0.5

    def conv(v):
        return np.asarray(v)[[1, 2, 0]]

    verts, normals, uv, rig, pivot, flutter, tri, lookup = [], [], [], [], [], [], [], {}
    me.calc_loop_triangles()
    for face in me.loop_triangles:
        for li in face.loops:
            i = me.loops[li].vertex_index
            u = me.uv_layers[0].data[li].uv[:]
            key = (i, round(u[0], 7), round(u[1], 7))
            if key not in lookup:
                lookup[key] = len(verts)
                q = conv(pos[i] - center)
                n = conv(normal[i])
                p = conv(piv[i] - center)
                verts.append(dict(zip(("x", "y", "z"), map(float, q), strict=False)))
                normals.append(dict(zip(("x", "y", "z"), map(float, n), strict=False)))
                uv.append(dict(x=float(u[0]), y=float(u[1])))
                rig.append(dict(x=float(part[i]), y=float(np.clip(weights[i], 0, 1)), z=float(fh[i]), w=float(fid[i])))
                pivot.append(dict(x=float(p[0]), y=float(p[1]), z=float(p[2]), w=float(np.clip(edge[i], 0, 1))))
                flutter.append(dict(x=float(trail[i]), y=float(fin[i, 2])))
            tri.append(lookup[key])
    parts = {str(int(p)): int((part == p).sum()) for p in np.unique(part)}
    return dict(schemaVersion=1, vertices=verts, normals=normals, uv=uv, triangles=tri, rig=rig, pivots=pivot, flutter=flutter), parts


def render_previews(fish, out, length):
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 24
    scene.cycles.use_denoising = True
    scene.render.resolution_x, scene.render.resolution_y = 1200, 720
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.view_transform = "AgX"
    world = bpy.data.worlds.new("Studio")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.075, 0.095, 0.13, 1)
    world.node_tree.nodes["Background"].inputs[1].default_value = 0.6
    scene.world = world
    L = length

    def area(name, loc, power, size):
        data = bpy.data.lights.new(name, "AREA")
        data.energy = power * (L / 0.04) ** 2
        data.shape = "DISK"
        data.size = size * L / 0.04
        ob = bpy.data.objects.new(name, data)
        scene.collection.objects.link(ob)
        ob.location = Vector(loc) * (L / 0.04)
        ob.rotation_euler = (-ob.location).to_track_quat("-Z", "Y").to_euler()

    area("Key", (0.025, -0.04, 0.045), 0.12, 0.06)
    area("Fill", (-0.03, -0.02, 0.01), 0.045, 0.05)
    area("Rim", (0, 0.03, 0.03), 0.1, 0.04)
    cam_data = bpy.data.cameras.new("PreviewCamera")
    cam = bpy.data.objects.new("PreviewCamera", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = 1.25 * L
    cam_data.clip_start = L / 400
    cam_data.clip_end = 100 * L
    files = []
    for name, loc in {"preview_side": (0, -2.25, 0.025), "preview_threequarter": (1.0, -2.125, 0.55)}.items():
        cam.location = Vector(loc) * L
        cam.rotation_euler = (-cam.location).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = str(out / (name + ".png"))
        bpy.ops.render.render(write_still=True)
        files.append(name + ".png")
    return files


def main():
    job = load_job()
    sys.path.insert(0, job["fishgenDir"])
    import fishgen as fg  # noqa: E402  — fish-kit 原始程式

    sid, stem, length = job["sid"], job["stem"], float(job["lengthM"])
    work, out = Path(job["workDir"]), Path(job["outDir"])
    (work / "scripts/fishgen/logs").mkdir(parents=True, exist_ok=True)
    out.mkdir(parents=True, exist_ok=True)
    fg.ROOT = str(work) + "/"
    fg.REF = str(Path(job["refDir"])) + "/"
    fg.OUT = str(work) + "/"
    fg.LOD_PARAMS = (56, 40, 22, 24, 12)
    fg.SPECIES[sid] = job["species"]
    fg.make(sid)
    fish = bpy.data.objects[sid]
    moved = fin_offset_fix(fish, length)
    coords = np.array([v.co[:] for v in fish.data.vertices])
    scale = length / np.ptp(coords[:, 0])
    for v in fish.data.vertices:
        v.co *= scale
    fish.data.update()
    mat = fish.data.materials[0]
    mat.surface_render_method = "DITHERED"
    mat.use_backface_culling = False
    atlas = next(n.image for n in mat.node_tree.nodes if n.type == "TEX_IMAGE")
    albedo = out / f"{stem}_Albedo.png"
    atlas.filepath_raw = str(albedo)
    atlas.file_format = "PNG"
    atlas.save()
    atlas.filepath = str(albedo)
    fish["species"] = job.get("scientificName", "")
    fish["total_length_m"] = length
    bpy.ops.object.select_all(action="DESELECT")
    fish.select_set(True)
    bpy.context.view_layer.objects.active = fish
    bpy.ops.export_scene.gltf(
        filepath=str(out / f"{stem}.glb"),
        export_format="GLB",
        use_selection=True,
        export_animations=False,
        export_skins=False,
        export_image_format="AUTO",
        export_attributes=True,
        export_extras=True,
    )
    motion, parts = motion_from_mesh(fish.data)
    (out / f"{stem}.motion.json").write_text(json.dumps(motion, separators=(",", ":")), encoding="utf-8")
    fish.data.calc_loop_triangles()
    coords = np.array([v.co[:] for v in fish.data.vertices])
    stats = dict(
        species=job.get("scientificName", ""),
        length_m=float(np.ptp(coords[:, 0])),
        width_m=float(np.ptp(coords[:, 1])),
        height_m=float(np.ptp(coords[:, 2])),
        vertices=len(motion["vertices"]),
        triangles=len(motion["triangles"]) // 3,
        parts=parts,
        texture_px=list(atlas.size),
        pect_vertices_moved=moved,
        shader="Aquarium/Fish Swim",
        animation="shared procedural FishAnimation; no baked clips",
    )
    (out / "model_stats.json").write_text(json.dumps(stats, ensure_ascii=False, indent=2), encoding="utf-8")
    analysis = work / "scripts/fishgen/logs" / f"{sid}_analysis.png"
    previews = render_previews(fish, out, length) if job.get("previews", True) else []
    atlas.pack()
    atlas.filepath = "//" + albedo.name
    bpy.ops.wm.save_as_mainfile(filepath=str(work / f"{stem}.blend"))
    print(
        "FISHSTUDIO_RESULT "
        + json.dumps(dict(stats=stats, previews=previews, analysis=str(analysis) if analysis.exists() else None), ensure_ascii=False)
    )


try:
    main()
except SystemExit:
    raise
except Exception as error:  # noqa: BLE001 — Blender 內的任何失敗都回報給服務
    import traceback

    traceback.print_exc()
    print(f"FISHSTUDIO_ERROR {type(error).__name__}: {error}")
    sys.exit(2)
