#!/usr/bin/env python3
"""Validate metadata and build installable Thunderstore/manual packages."""
import argparse
import hashlib
import json
import re
import shutil
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DIST = ROOT / "dist"
STAGE = DIST / "package"
PLUGIN_DIR = STAGE / "BepInEx" / "plugins" / "DspPowerPriority"


def validate():
    info = json.loads((ROOT / "info.json").read_text(encoding="utf-8"))
    manifest = json.loads((ROOT / "manifest.json").read_text(encoding="utf-8"))
    plugin_src = (ROOT / "src" / "Plugin.cs").read_text(encoding="utf-8")
    match = re.search(r'PluginVersion\s*=\s*"([^"]+)"', plugin_src)
    assert match, "PluginVersion constant not found in src/Plugin.cs"
    # BepInEx reports PluginVersion to the game and to error reports, so it must
    # never drift from the package metadata.
    assert info["author"] == "Tat-Akat-153"
    assert info["version"] == manifest["version_number"] == match.group(1)
    assert info["guid"] == "tat.akat153.dsppowerpriority"
    assert info["description"] and info["description_zh"] and info["description_en"]
    assert info["entry"].endswith("DspPowerPriority.dll")
    assert info["repository"].endswith("/Tat-Akat-153/DspPowerPriority")
    assert manifest["dependencies"] == ["xiaoye97-BepInEx-5.4.17"]
    for name in ("README.md", "CHANGELOG.md", "LICENSE", "icon.png"):
        assert (ROOT / name).is_file(), name
    dll = ROOT / "bin" / "Release" / "DspPowerPriority.dll"
    assert dll.is_file() and dll.stat().st_size > 10000
    return info, manifest, dll


def package(info, dll):
    if STAGE.exists():
        shutil.rmtree(STAGE)
    PLUGIN_DIR.mkdir(parents=True)
    shutil.copy2(dll, PLUGIN_DIR / "DspPowerPriority.dll")
    for name in ("info.json", "README.md", "CHANGELOG.md", "LICENSE", "icon.png"):
        shutil.copy2(ROOT / name, PLUGIN_DIR / name)

    # Thunderstore expects manifest.json/icon/README at the archive root. The
    # DLL stays under BepInEx/plugins so both r2modman and manual users work.
    for name in ("manifest.json", "info.json", "README.md", "CHANGELOG.md", "icon.png"):
        shutil.copy2(ROOT / name, STAGE / name)

    zip_path = DIST / "DspPowerPriority.zip"
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for p in sorted(STAGE.rglob("*")):
            if p.is_file():
                z.write(p, p.relative_to(STAGE).as_posix())

    # A root-level plugin-info variant for managers that extract directly into
    # BepInEx/plugins is already included in the folder above. Also publish the
    # raw DLL for users who only need to update an existing installation.
    shutil.copy2(dll, DIST / "DspPowerPriority.dll")
    digest = hashlib.sha256(zip_path.read_bytes()).hexdigest()
    dll_digest = hashlib.sha256(dll.read_bytes()).hexdigest()
    (DIST / "SHA256SUMS.txt").write_text(
        f"{digest}  DspPowerPriority.zip\n{dll_digest}  DspPowerPriority.dll\n",
        encoding="utf-8",
    )
    with zipfile.ZipFile(zip_path) as z:
        bad = z.testzip()
        assert bad is None, bad
        names = z.namelist()
        assert "manifest.json" in names and "icon.png" in names
        assert "BepInEx/plugins/DspPowerPriority/DspPowerPriority.dll" in names
        assert "BepInEx/plugins/DspPowerPriority/info.json" in names
    print(f"Package: {zip_path} ({zip_path.stat().st_size} bytes)")
    print(f"SHA256:  {digest}")
    print("Archive entries:")
    for n in names:
        print("  " + n)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--skip-build", action="store_true")
    args = parser.parse_args()
    DIST.mkdir(exist_ok=True)
    info, manifest, dll = validate()
    package(info, dll)


if __name__ == "__main__":
    main()
