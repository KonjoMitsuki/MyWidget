"""Package only the portable files; never traverse a user's live Data or Widgets folders."""
from pathlib import Path
import hashlib
import json
import re
import shutil
import struct
import zipfile

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "dist"
APP = ROOT / "src" / "DesktopWidgets" / "bin" / "Release" / "net48"
SAMPLE = ROOT / "src" / "Widgets" / "Sample" / "bin" / "Release" / "net48"
FILES = {
    "DesktopWidgets.exe": APP / "DesktopWidgets.exe",
    "DesktopWidgets.exe.config": APP / "DesktopWidgets.exe.config",
    "DesktopWidgets.Api.dll": APP / "DesktopWidgets.Api.dll",
    "Widgets/Sample/Sample.dll": SAMPLE / "Sample.dll",
    "Widgets/Sample/manifest.json": SAMPLE / "manifest.json",
    "README.md": ROOT / "README.md",
    "docs/Plugin.md": ROOT / "docs" / "Plugin.md",
    "docs/Verification.md": ROOT / "docs" / "Verification.md",
}


def check_image(binary):
    if binary[:2] != b"MZ":
        raise ValueError("Expected a Windows executable")
    pe, = struct.unpack_from("<I", binary, 0x3C)
    if binary[pe:pe + 6] != b"PE\0\0\x64\x86":
        raise ValueError("Expected AMD64")
    magic, = struct.unpack_from("<H", binary, pe + 24)
    subsystem, = struct.unpack_from("<H", binary, pe + 24 + 68)
    if magic != 0x20B or subsystem != 2:
        raise ValueError("Expected a PE32+ Windows GUI executable")


def stage_widgets():
    ids = set()
    for manifest in sorted((ROOT / "src" / "Widgets").glob("*/manifest.json")):
        folder = manifest.parent
        meta = json.loads(manifest.read_text(encoding="utf-8-sig"))
        ident = meta["id"]
        name = meta["assembly"]
        if not re.fullmatch(r"[a-z][a-z0-9_.-]{0,63}", ident) or ident in ids:
            raise ValueError(f"Invalid or duplicate widget ID in {manifest}")
        ids.add(ident)
        if not re.fullmatch(r"[A-Za-z0-9_][A-Za-z0-9_.-]{0,119}\.[dD][lL][lL]", name) or meta["apiVersion"] != 1:
            raise ValueError(f"Unsupported widget in {manifest}")
        dll = folder / "bin" / "Release" / "net48" / name
        destination = OUT / "Widgets-only" / folder.name
        destination.mkdir(exist_ok=True, parents=True)
        shutil.copyfile(manifest, destination / "manifest.json")
        shutil.copyfile(dll, destination / name)
        print(f"Widget {ident}: {dll.stat().st_size:,} bytes")


def package():
    files = {name: path.read_bytes() for name, path in FILES.items()}
    check_image(files["DesktopWidgets.exe"])
    manifest = json.loads(files["Widgets/Sample/manifest.json"].decode("utf-8-sig"))
    if manifest["assembly"] != "Sample.dll" or manifest["apiVersion"] != 1:
        raise ValueError("Unexpected Sample package")
    if files["DesktopWidgets.Api.dll"] != (SAMPLE / "DesktopWidgets.Api.dll").read_bytes():
        raise ValueError("Host and Sample API assemblies differ")
    size = sum(map(len, files.values()))
    exe = len(files["DesktopWidgets.exe"])
    if exe > 5_000_000 or size > 10_000_000:
        raise ValueError(f"Size budget exceeded: exe={exe}, portable={size}")
    OUT.mkdir(exist_ok=True)
    path = OUT / "DesktopWidgets-win-x64.zip"
    with zipfile.ZipFile(path, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as output:
        for name, data in files.items():
            info = zipfile.ZipInfo("DesktopWidgets/" + name)
            info.external_attr = 0o644 << 16
            output.writestr(info, data, compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)
    with zipfile.ZipFile(path) as result:
        if result.testzip() is not None or len(result.namelist()) != len(files):
            raise ValueError("Archive integrity check failed")
        for name, data in files.items():
            if result.read("DesktopWidgets/" + name) != data:
                raise ValueError("Archive differs from input: " + name)
    digest = hashlib.sha256(path.read_bytes()).hexdigest()
    path.with_suffix(".zip.sha256").write_text(digest + "  " + path.name + "\n", encoding="ascii")
    for name, source in FILES.items():
        destination = OUT / "DesktopWidgets" / name
        destination.parent.mkdir(exist_ok=True, parents=True)
        shutil.copyfile(source, destination)
    print(f"EXE {exe:,} bytes, portable {size:,} bytes, ZIP {path.stat().st_size:,} bytes")
    print("SHA-256", digest)


if __name__ == "__main__":
    stage_widgets()
    package()
