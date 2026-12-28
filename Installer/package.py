"""Build self-contained Avalonia desktop packages with Python 3.10+ and the .NET 10 SDK."""
import argparse
import hashlib
import io
import json
from pathlib import Path
import plistlib
import struct
import subprocess
import tarfile
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[1]
DESKTOP = ROOT / "src/MiniDSPSharp.Desktop"
OUTPUT = ROOT / "bin/installers"
APP = "MiniDSPSharp.Desktop"
ICON = (DESKTOP / "Assets/DansMiniDSP.png").read_bytes()
TARGETS = ("osx-arm64", "osx-x64", "linux-x64", "linux-arm64")


def payload(folder):
    files = {p.relative_to(folder).as_posix(): p.read_bytes() for p in folder.rglob("*") if p.is_file()}
    files["MiniDSPSharp-LICENSE.txt"] = (ROOT / "LICENSE").read_bytes()
    deps = json.loads(files[APP + ".deps.json"].decode("utf-8-sig"))["libraries"]
    notices = ["Dan's miniDSP incorporates work from Mathieu Rene's minidsp-rs (Apache-2.0)",
               "https://github.com/mrene/minidsp-rs", ""]
    assets = json.loads((DESKTOP / "obj/project.assets.json").read_text(encoding="utf-8-sig"))
    for lib, meta in deps.items():
        if meta["type"] == "runtimepack":
            lib = lib.removeprefix("runtimepack.")
            meta = {"type": "package", "path": lib.lower()}
        if meta["type"] != "package":
            continue
        notices.append("https://www.nuget.org/packages/" + lib)
        for cache in assets["packageFolders"]:
            directory = Path(cache) / meta["path"]
            if directory.is_dir():
                for p in directory.iterdir():
                    if p.is_file() and p.name.lower().startswith(("license", "notice", "thirdparty")):
                        files["licenses/" + lib.replace("/", "-") + "/" + p.name] = p.read_bytes()
                break
    files["Dependencies.txt"] = "\n".join(notices).encode()
    return files


def mac(files, version, rid):
    name = f"DansMiniDSP-{version}-{rid}.zip"
    info = dict(CFBundleName="Dan's miniDSP", CFBundleDisplayName="Dan's miniDSP",
                CFBundleIdentifier="com.github.DanieBarnardo.MiniDSPSharp",
                CFBundleExecutable=APP, CFBundlePackageType="APPL",
                CFBundleShortVersionString=version, CFBundleVersion=version,
                CFBundleIconFile="AppIcon.icns", NSHighResolutionCapable=True,
                NSPrincipalClass="NSApplication")
    base = "Dan's miniDSP.app/Contents/"
    assert struct.unpack(">II", ICON[16:24]) == (512, 512)
    icon = struct.pack(">4sI4sI", b"icns", len(ICON)+16, b"ic09", len(ICON)+8) + ICON
    with zipfile.ZipFile(OUTPUT / name, "w") as archive:
        def write(path, data, executable=False):
            entry = zipfile.ZipInfo(base + path)
            entry.create_system = 3
            entry.external_attr = (0o100755 if executable else 0o100644) << 16
            archive.writestr(entry, data, compress_type=zipfile.ZIP_DEFLATED)

        write("Info.plist", plistlib.dumps(info))
        write("Resources/AppIcon.icns", icon)
        for path, data in files.items():
            write("MacOS/" + path, data, path in (APP, "createdump") or path.endswith(".dylib"))
    return OUTPUT / name


def tar(entries):
    output = io.BytesIO()
    with tarfile.open(fileobj=output, mode="w:gz", compresslevel=3, format=tarfile.GNU_FORMAT) as archive:
        directories = {p.as_posix() for path in entries for p in Path(path).parents if p != Path(".")}
        for directory in sorted(directories):
            entry = tarfile.TarInfo("./" + directory + "/")
            entry.type, entry.mode = tarfile.DIRTYPE, 0o755
            entry.uname = entry.gname = "root"
            archive.addfile(entry)
        for path, (data, mode) in entries.items():
            entry = tarfile.TarInfo("./" + path)
            entry.size, entry.mode = len(data), mode
            entry.uname = entry.gname = "root"
            archive.addfile(entry, io.BytesIO(data))
    return output.getvalue()


def linux(files, version, rid):
    arch = "amd64" if rid == "linux-x64" else "arm64"
    output = OUTPUT / f"dans-minidsp_{version}_{arch}.deb"
    prefix = "usr/lib/dans-minidsp/"
    data = {prefix + path: (content, 0o755 if path in (APP, "createdump") else 0o644)
            for path, content in files.items()}
    data["usr/bin/dans-minidsp"] = (b'#!/bin/sh\nexec /usr/lib/dans-minidsp/MiniDSPSharp.Desktop "$@"\n', 0o755)
    data["usr/share/pixmaps/dans-minidsp.png"] = (ICON, 0o644)
    data["usr/share/applications/dans-minidsp.desktop"] = (b"""[Desktop Entry]
Type=Application
Name=Dan's miniDSP
Exec=dans-minidsp
Icon=dans-minidsp
Categories=AudioVideo;Audio;
Terminal=false
Actions=Two;Ten;

[Desktop Action Two]
Name=2x4 HD Demo
Exec=dans-minidsp --demo

[Desktop Action Ten]
Name=10x10 HD Demo
Exec=dans-minidsp --demo-10x10
""", 0o644)
    # Active local seat only. The shared Microchip VID/PID needs manual identification.
    data["usr/lib/udev/rules.d/70-dans-minidsp.rules"] = (
        b'SUBSYSTEM=="hidraw", ATTRS{idVendor}=="2752", TAG+="uaccess"\n', 0o644)
    control = f"""Package: dans-minidsp
Version: {version}
Section: sound
Priority: optional
Architecture: {arch}
Maintainer: Danie Barnardo <DanieBarnardo@users.noreply.github.com>
Installed-Size: {sum((len(content)+1023)//1024 for content, _ in data.values())}
Depends: libc6, libgcc-s1, libstdc++6, libx11-6, libx11-xcb1, libice6, libsm6, libfontconfig1, libfreetype6, libudev1, libssl3 | libssl3t64, libicu78 | libicu76 | libicu74 | libicu72 | libicu70, zlib1g
Description: Dan's miniDSP desktop controller and offline simulator
 Includes 2x4 HD and 10x10 HD preset editing and a private .NET runtime.
"""
    # Debian binary package: three standard ar members. No root or build-host dpkg needed.
    with output.open("wb") as stream:
        stream.write(b"!<arch>\n")
        for name, body in [("debian-binary", b"2.0\n"),
                           ("control.tar.gz", tar({"control": (control.encode(), 0o644)})),
                           ("data.tar.gz", tar(data))]:
            stream.write(f"{name:<16}{0:<12}{0:<6}{0:<6}{'100644':<8}{len(body):<10}`\n".encode())
            stream.write(body)
            if len(body) % 2:
                stream.write(b"\n")
    return output


def verify(package, rid, files):
    if rid.startswith("osx"):
        with zipfile.ZipFile(package) as z:
            base = "Dan's miniDSP.app/Contents/"
            info = plistlib.loads(z.read(base + "Info.plist"))
            exe = base + "MacOS/" + info["CFBundleExecutable"]
            assert (z.getinfo(exe).external_attr >> 16) & 0o111
            assert z.read(exe)[:8] == struct.pack("<II", 0xfeedfacf, 0x0100000c if rid.endswith("arm64") else 0x01000007)
            assert z.read(base + "Resources/AppIcon.icns").startswith(b"icns")
            for path, data in files.items():
                assert z.read(base + "MacOS/" + path) == data
            assert "libAvaloniaNative.dylib" in files
    else:
        with package.open("rb") as stream:
            assert stream.read(8) == b"!<arch>\n"
            for name in ("debian-binary", "control.tar.gz", "data.tar.gz"):
                header = stream.read(60)
                assert header[:16].strip().decode() == name
                body = stream.read(int(header[48:58]))
                stream.read(len(body) % 2)
                if name == "debian-binary":
                    assert body == b"2.0\n"
                    continue
                with tarfile.open(fileobj=io.BytesIO(body)) as archive:
                    if name == "control.tar.gz":
                        assert b"Package: dans-minidsp" in archive.extractfile("./control").read()
                    else:
                        prefix = "./usr/lib/dans-minidsp/"
                        for path, data in files.items():
                            assert archive.extractfile(prefix + path).read() == data
                        for path in ("./usr/bin/dans-minidsp", prefix + APP):
                            assert archive.getmember(path).mode == 0o755
                        assert "libSkiaSharp.so" in files
                        assert files[APP][:4] == b"\x7fELF"
                        assert int.from_bytes(files[APP][18:20], "little") == (183 if rid.endswith("arm64") else 62)
    for file in (APP + ".dll", "HidSharp.dll", "MiniDSPSharp-LICENSE.txt"):
        assert file in files
    digest = hashlib.sha256(package.read_bytes()).hexdigest()
    package.with_name(package.name + ".sha256").write_text(f"{digest}  {package.name}\n", encoding="ascii", newline="\n")
    print(f"Verified {package.name}  {digest}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("target", choices=TARGETS)
    parser.add_argument("--published", type=Path, help="Package an existing self-contained desktop publish directory")
    args = parser.parse_args()
    rid = args.target
    OUTPUT.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory() as tmp:
        if args.published is None:
            subprocess.run(["dotnet", "publish", str(DESKTOP), "-c", "Release", "-r", rid,
                            "--self-contained", "true", "-p:DebugType=None", "-o", tmp], check=True)
        files = payload(args.published or Path(tmp))
        deps = json.loads(files[APP + ".deps.json"].decode("utf-8-sig"))
        if not deps["runtimeTarget"]["name"].endswith("/" + rid):
            parser.error("Wrong publish target")
        version = next(key.split("/")[1] for key in deps["libraries"] if key.startswith(APP + "/"))
        build = mac if rid.startswith("osx") else linux
        verify(build(files, version, rid), rid, files)


if __name__ == "__main__":
    main()
