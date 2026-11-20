"""以 Blender 背景模式匯出原始孔雀魚骨架；不覆寫原始 blend 或靜態 FBX。

blender -b --factory-startup -P Assets/_Project/Editor/Setup/ExportGuppyRig.py
"""
from pathlib import Path
import json
import bpy


def main():
    project = Path(__file__).resolve().parents[4]
    source = project / "ArtSource/Guppy/Guppy.blend"
    output = project / "Assets/_Project/Art/Models/Fish/GuppyRigged/Guppy_Rigged.fbx"
    output.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.open_mainfile(filepath=str(source))
    scene = bpy.context.scene
    armature = bpy.data.objects["Armature"]
    action = armature.animation_data.action
    scene.frame_start = 0
    scene.frame_end = 96
    scene.frame_set(0)
    bpy.ops.object.select_all(action="DESELECT")
    selected = [armature] + [o for o in scene.objects if o.type == "MESH" and o.parent == armature]
    for obj in selected:
        # 舊檔把骨架停用於視窗；只呼叫 hide_set 無法解除 hide_viewport。
        obj.hide_viewport = False
        obj.hide_set(False)
        obj.select_set(True)
    bpy.context.view_layer.update()
    if armature not in bpy.context.selected_objects:
        raise RuntimeError("骨架未進入 FBX 匯出選取範圍")
    bpy.context.view_layer.objects.active = armature
    bpy.ops.export_scene.fbx(
        filepath=str(output), use_selection=True, object_types={"ARMATURE", "MESH"},
        axis_forward="-Z", axis_up="Y", global_scale=1.0,
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_UNITS",
        use_mesh_modifiers=True, mesh_smooth_type="FACE", use_tspace=True,
        add_leaf_bones=False, use_armature_deform_only=False,
        armature_nodetype="ROOT", bake_anim=True, bake_anim_use_all_bones=True,
        bake_anim_use_nla_strips=False, bake_anim_use_all_actions=False,
        bake_anim_force_startend_keying=True, bake_anim_step=1.0,
        bake_anim_simplify_factor=0.0, path_mode="STRIP", embed_textures=False,
    )
    manifest = {"source": "ArtSource/Guppy/Guppy.blend", "action": action.name,
                "bones": len(armature.data.bones), "meshes": len(selected) - 1,
                "firstFrame": 0, "lastFrame": 96, "fps": scene.render.fps / scene.render.fps_base}
    output.with_suffix(".source.json").write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n")
    print("GUPPY_EXPORT " + json.dumps(manifest))


if __name__ == "__main__":
    main()
