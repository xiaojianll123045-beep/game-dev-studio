"""Assemble self-contained, loose-file DLCs and render catalogue thumbnails from their meshes."""

import json
import shutil
import struct
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[2]
GALLERY = ROOT / "dev_tests/supporter_gallery"
sys.path.insert(0, str(GALLERY / "authoring"))
import mesh
from props import GROUPS, prop


def write_json(path, content):
    path.write_text(
        json.dumps(content, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )


def thumbnail(path, output):
    data = path.read_bytes()
    header_size = struct.unpack_from("<I", data, 12)[0]
    doc = json.loads(data[20 : 20 + header_size])
    binary = memoryview(data)[28 + header_size :]

    def read(i):
        a = doc["accessors"][i]
        view = doc["bufferViews"][a["bufferView"]]
        count = {"VEC3": 3, "SCALAR": 1}[a["type"]]
        dtype = {5126: "<f4", 5123: "<u2", 5125: "<u4"}[a["componentType"]]
        return np.frombuffer(
            binary,
            dtype,
            count=a["count"] * count,
            offset=view.get("byteOffset", 0) + a.get("byteOffset", 0),
        ).reshape((-1, count))

    faces = []
    depths = []
    colors = []
    camera = np.array([0.48, 0.52, 1.0])
    camera /= np.linalg.norm(camera)
    right = np.cross([0, 1, 0], camera)
    right /= np.linalg.norm(right)
    down = np.cross(right, camera)
    light = np.array([-0.48, 0.80, 0.65])
    light /= np.linalg.norm(light)

    def visit(i, parent):
        node = doc["nodes"][i]
        position = parent + np.array(node.get("translation", [0, 0, 0]))
        if "mesh" in node:
            for primitive in doc["meshes"][node["mesh"]]["primitives"]:
                mat = doc["materials"][primitive["material"]]
                if mat.get("alphaMode") == "BLEND":
                    continue
                rgb = np.array(mat["pbrMetallicRoughness"]["baseColorFactor"][:3])
                rgb = np.where(
                    rgb < 0.0031308, rgb * 12.92, 1.055 * np.power(rgb, 1 / 2.4) - 0.055
                )
                points = read(primitive["attributes"]["POSITION"]) + position
                tris = read(primitive["indices"]).reshape((-1, 3))
                normal = read(primitive["attributes"]["NORMAL"])[tris].mean(axis=1)
                mask = (normal @ camera) > 0
                tris = tris[mask]
                normal = normal[mask]
                if not tris.size:
                    continue
                faces.append((points @ np.array([right, down]).T)[tris])
                depths.append((points @ camera)[tris].mean(axis=1))
                colors.append(
                    np.clip(
                        rgb[None, :]
                        * (0.78 + 0.26 * np.maximum(0, normal @ light)[:, None])
                        * 255,
                        0,
                        255,
                    ).astype("uint8")
                )
        for child in node.get("children", []):
            visit(child, position)

    visit(doc["scenes"][0]["nodes"][0], np.zeros(3))
    faces = np.concatenate(faces)
    colors = np.concatenate(colors)
    depths = np.concatenate(depths)
    low = faces.min(axis=(0, 1))
    high = faces.max(axis=(0, 1))
    faces = (faces - (low + high) / 2) * (232 / max(high - low)) + 128
    image = Image.new("RGBA", (256, 256))
    draw = ImageDraw.Draw(image)
    for i in np.argsort(depths):
        draw.polygon([tuple(p) for p in faces[i]], fill=tuple(colors[i]) + (255,))
    image.resize((96, 96), Image.Resampling.LANCZOS).save(output)


def main():
    originals = json.loads((GALLERY / "catalog.json").read_text("utf-8-sig"))
    wardrobe = ROOT / "DLC/supporter_wardrobe"
    premium = ROOT / "DLC/supporter_launch_night"
    packs = [
        (
            wardrobe,
            5797520,
            "低挡",
            "Low Tier",
            "这是一份开发者支持包。为感谢你支持游戏的后续开发，我们随包赠送 16 套员工外观。启用后按名册顺序自动穿戴，创始人也在其中。",
            "This developer supporter pack helps fund ongoing development. As a thank-you, your staff receive 16 outfits that cycle automatically in roster order, including the founder.",
        ),
        (
            premium,
            5797540,
            "高挡",
            "High Tier",
            "这是一份开发者支持包。为感谢你支持游戏的后续开发，我们随包赠送 28 套员工外观、16 件展陈建筑和 48 件小装饰，已包含低挡支持包的全部赠礼。",
            "This developer supporter pack helps fund ongoing development. Our thank-you gift includes 28 outfits, 16 exhibit pieces, and 48 decorative props, including every gift from the lower-tier pack.",
        ),
    ]
    russian_names = json.loads((ROOT / "locales/inline_ru.json").read_text("utf-8"))
    for pack, app_id, title, en, desc, desc_en in packs:
        for directory in ["models", "icons"]:
            (pack / directory).mkdir(parents=True, exist_ok=True)
        manifest = dict(
            type="cosmetics",
            steam_app_id=app_id,
            version="1.0.0",
            author="Uncle Wang Studio",
        )
        manifest["steam_depot_id"] = app_id
        manifest["min_game_version"] = "0.2.1"
        manifest["api_version"] = 1
        manifest["catalog"] = "catalog_v1.json"
        manifest["required_interfaces"] = ["dlc_api_version"]
        write_json(pack / "dlc.json", manifest)
        write_json(
            pack / "dlc_zh.json",
            dict(
                name="游戏开发商：开发者支持包 - " + title,
                description=desc + " 内容仅影响外观。",
            ),
        )
        write_json(
            pack / "dlc_en.json",
            dict(
                name="Game Developer Tycoon: Developer Supporter Pack - " + en,
                description=desc_en + " All content is cosmetic.",
            ),
        )
        entries = []
        for original in originals:
            id = original["id"]
            basic = id[0] == "P" and int(id[1:]) <= 16
            if pack == wardrobe and not basic:
                continue
            entry = dict(original, category="outfit" if id[0] == "P" else "exhibit")
            entries.append(entry)
            shutil.copyfile(
                GALLERY / "models" / (id + ".glb"), pack / "models" / (id + ".glb")
            )
            if pack == premium and basic:
                shutil.copyfile(
                    wardrobe / "icons" / (id + ".png"), pack / "icons" / (id + ".png")
                )
            else:
                thumbnail(
                    pack / "models" / (id + ".glb"), pack / "icons" / (id + ".png")
                )
        if pack == premium:
            mesh.OUT = pack / "models"
            for group, items in GROUPS:
                for zh, en_name in items:
                    number = len(entries) - len(originals) + 1
                    id = f"D{number:02}"
                    entries.append(dict(id=id, zh=zh, en=en_name, category=group))
                    prop(number).save(id)
                    thumbnail(mesh.OUT / (id + ".glb"), pack / "icons" / (id + ".png"))
        for entry in entries:
            entry["ru"] = russian_names[entry["en"]]
        # Translated item names are edited in the shipped catalogs and keyed by stable item ID.
        catalog = pack / "catalog_v1.json"
        if catalog.exists():
            previous = {item["id"]: item for item in json.loads(catalog.read_text("utf-8-sig"))}
            languages = {path.stem for path in (ROOT / "locales/development").glob("*.json")}
            for entry in entries:
                for code, text in previous.get(entry["id"], {}).items():
                    if code in languages and code not in entry:
                        entry[code] = text
        write_json(catalog, entries)


if __name__ == "__main__":
    main()
