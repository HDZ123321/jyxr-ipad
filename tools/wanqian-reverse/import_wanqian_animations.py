"""Convert decrypted Wanqian 3.96 Animations/animations.xml + PNG frames into Godot 4 AnimationLibrary .tres files.

Usage:
    py -3 tools/wanqian-reverse/import_wanqian_animations.py \
        --animations-xml <path-to-decrypted-animations.xml> \
        --frames-dir <path-to-wanqian/Animations> \
        --godot-root src/Game.Godot \
        [--overwrite]
"""

from __future__ import annotations

import argparse
import shutil
import struct
import xml.etree.ElementTree as ET
from collections import defaultdict
from pathlib import Path

ROLE_TAG_TO_GODOT_ANIM = {
    "stand": "idle",
    "idle": "idle",
    "move": "move",
    "attack": "attack",
    "beattack": "hit",
    "hit": "hit",
}

REQUIRED_ROLE_ANIMS = ("idle", "move", "attack", "hit")


def read_png_size(path: Path) -> tuple[int, int]:
    with path.open("rb") as f:
        header = f.read(24)
        if len(header) < 24 or header[:8] != b"\x89PNG\r\n\x1a\n":
            return (120, 160)
        w, h = struct.unpack(">II", header[16:24])
        return (w, h)


def build_tres(
    anim_type: str,
    frames_by_anim: dict[str, list[tuple[str, float, float, float, int, int]]],
) -> str:
    ext_lines: list[str] = []
    tex_id_by_path: dict[str, str] = {}
    next_id = 1

    for frames in frames_by_anim.values():
        for res_path, _, _, _, _, _ in frames:
            if res_path not in tex_id_by_path:
                eid = f"{next_id}_wq"
                tex_id_by_path[res_path] = eid
                ext_lines.append(f'[ext_resource type="Texture2D" path="{res_path}" id="{eid}"]')
                next_id += 1

    sub_blocks: list[str] = []
    lib_entries: list[str] = []
    fps = 6.0 if anim_type == "role" else 10.0

    for gname, frames in frames_by_anim.items():
        sid = f"Animation_{gname}"
        dur = max(1.0 / fps, len(frames) / fps)
        times = ", ".join(f"{i / fps:.6f}" for i in range(len(frames)))
        trans = ", ".join("1" for _ in frames)
        vals = ", ".join(f'ExtResource("{tex_id_by_path[p]}")' for p, _, _, _, _, _ in frames)
        # Unity Sprite.Create pivot=(x, y) from bottom-left -> Godot Sprite2D(centered=false) offset in unscaled texture px
        offsets = ", ".join(
            f"Vector2({-x * w:.4f}, {-(1.0 - y) * h:.4f})"
            for _, x, y, _, w, h in frames
        )
        scales = ", ".join(
            f"Vector2({sc:.4f}, {sc:.4f})"
            for _, _, _, sc, _, _ in frames
        )
        loop_mode = "loop_mode = 1\n" if gname in ("idle", "move") else ""
        sub_blocks.append(
            f'[sub_resource type="Animation" id="{sid}"]\n'
            f'resource_name = "{gname}"\n'
            f'length = {dur:.6f}\n'
            f'{loop_mode}'
            f'tracks/0/type = "value"\n'
            f'tracks/0/imported = false\n'
            f'tracks/0/enabled = true\n'
            f'tracks/0/path = NodePath("Sprite:texture")\n'
            f'tracks/0/interp = 0\n'
            f'tracks/0/loop_wrap = true\n'
            f'tracks/0/keys = {{\n'
            f'"times": PackedFloat32Array({times}),\n'
            f'"transitions": PackedFloat32Array({trans}),\n'
            f'"update": 1,\n'
            f'"values": [{vals}]\n'
            f'}}\n'
            f'tracks/1/type = "value"\n'
            f'tracks/1/imported = false\n'
            f'tracks/1/enabled = true\n'
            f'tracks/1/path = NodePath("Sprite:offset")\n'
            f'tracks/1/interp = 0\n'
            f'tracks/1/loop_wrap = true\n'
            f'tracks/1/keys = {{\n'
            f'"times": PackedFloat32Array({times}),\n'
            f'"transitions": PackedFloat32Array({trans}),\n'
            f'"update": 1,\n'
            f'"values": [{offsets}]\n'
            f'}}\n'
            f'tracks/2/type = "value"\n'
            f'tracks/2/imported = false\n'
            f'tracks/2/enabled = true\n'
            f'tracks/2/path = NodePath("Sprite:scale")\n'
            f'tracks/2/interp = 0\n'
            f'tracks/2/loop_wrap = true\n'
            f'tracks/2/keys = {{\n'
            f'"times": PackedFloat32Array({times}),\n'
            f'"transitions": PackedFloat32Array({trans}),\n'
            f'"update": 1,\n'
            f'"values": [{scales}]\n'
            f'}}\n'
        )
        lib_entries.append(f'&"{gname}": SubResource("{sid}")')

    header = '[gd_resource type="AnimationLibrary" format=3]\n\n'
    ext_sec = "\n".join(ext_lines) + "\n\n"
    sub_sec = "\n".join(sub_blocks) + "\n"
    res_sec = "[resource]\n_data = {\n" + ",\n".join(lib_entries) + "\n}\n"
    return header + ext_sec + sub_sec + res_sec


def main() -> None:
    parser = argparse.ArgumentParser(description="Import Wanqian 3.96 custom animations into Godot AnimationLibrary .tres.")
    parser.add_argument("--animations-xml", type=Path, required=True)
    parser.add_argument("--frames-dir", type=Path, required=True)
    parser.add_argument("--godot-root", type=Path, required=True)
    parser.add_argument("--overwrite", action="store_true")
    parser.add_argument("--dry-run", action="store_true")
    args = parser.parse_args()

    root = ET.parse(args.animations_xml).getroot()
    imported = 0
    skipped = 0
    copied_pngs = 0

    for anim in root.findall("animation"):
        name = (anim.get("name") or "").strip()
        atype = (anim.get("type") or "role").strip().lower()
        if not name:
            continue
        sub_dir = "combatant" if atype == "role" else "skill"
        out_tres = args.godot_root / "assets" / "animation" / sub_dir / f"{name}.tres"
        if out_tres.exists() and not args.overwrite:
            skipped += 1
            continue

        frames_by_anim: dict[str, list[tuple[str, float, float, float, int, int]]] = defaultdict(list)
        for fr in anim.findall("frame"):
            raw_tag = (fr.get("tag") or "stand").strip().lower()
            gname = ROLE_TAG_TO_GODOT_ANIM.get(raw_tag, raw_tag) if atype == "role" else "default"
            rel_file = (fr.get("file") or "").strip().replace("\\", "/")
            if not rel_file:
                continue
            src_png = args.frames_dir / rel_file
            if not src_png.is_file():
                continue
            w, h = read_png_size(src_png)
            dst_rel = f"assets/art/wanqian_anim/{rel_file.lower()}"
            dst_png = args.godot_root / dst_rel
            if not args.dry_run:
                dst_png.parent.mkdir(parents=True, exist_ok=True)
                if not dst_png.exists():
                    shutil.copy2(src_png, dst_png)
                    copied_pngs += 1
            x = float(fr.get("x") or 0.5)
            y = float(fr.get("y") or 0.0)
            scale = float(fr.get("scale") or 1.0)
            frames_by_anim[gname].append((f"res://{dst_rel}", x, y, scale, w, h))

        if not frames_by_anim:
            skipped += 1
            continue

        if atype == "role":
            fallback = frames_by_anim.get("idle") or next(iter(frames_by_anim.values()))
            for req in REQUIRED_ROLE_ANIMS:
                if req not in frames_by_anim:
                    frames_by_anim[req] = list(fallback)

        if not args.dry_run:
            out_tres.parent.mkdir(parents=True, exist_ok=True)
            out_tres.write_text(build_tres(atype, frames_by_anim), encoding="utf-8")
        imported += 1

    print(
        f"Wanqian custom animations: imported={imported}, skipped={skipped}, "
        f"copied_pngs={copied_pngs} (dry_run={args.dry_run})"
    )


if __name__ == "__main__":
    main()
