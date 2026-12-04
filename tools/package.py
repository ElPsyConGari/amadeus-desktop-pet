"""Package the Windows launcher with the release avatar and companion extension."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import struct
import subprocess
import tempfile
from zipfile import ZipFile, ZIP_DEFLATED

ROOT = Path(__file__).resolve().parents[1]
LAUNCHER = ROOT / "launcher"


def release_vrm(source):
    data = source.read_bytes()
    magic, version, total, length, tag = struct.unpack_from("<4sIII4s", data)
    if (magic, version, total, tag) != (b"glTF", 2, len(data), b"JSON"):
        raise ValueError("Expected a GLB with VRM 1.0 metadata")
    doc = json.loads(data[20:20 + length])
    meta = doc["extensions"]["VRMC_vrm"]["meta"]
    if meta["name"] != "Amadeus | Chibi Kurisu" or meta["version"] != "1.15":
        raise ValueError("Select the production Q-version wardrobe avatar")
    # Players can use this packaged avatar personally. Do not relicense the
    # character IP or grant a separate right to redistribute the model.
    meta.update(avatarPermission="everyone", allowRedistribution=False,
                commercialUsage="personalNonProfit", creditNotation="required")
    meta["authors"] = ["ElPsyConGari / Amadeus desktop pet project"]
    meta["references"] = ["https://github.com/ElPsyConGari/amadeus-desktop-pet"]
    chunk = json.dumps(doc, ensure_ascii=False, separators=(",", ":")).encode()
    chunk += b" " * (-len(chunk) % 4)
    rest = data[20 + length:]
    return struct.pack("<4sIII4s", magic, version, 20 + len(chunk) + len(rest),
                       len(chunk), tag) + chunk + rest


def pack(args):
    resources = {
        "AmadeusDesk.dll": args.assemblies / "AmadeusDesk.dll",
        "WireAmadeus.exe": args.assemblies / "WireAmadeus.exe",
        "Mono.Cecil.dll": args.assemblies / "Mono.Cecil.dll",
        "DrPepper.png": args.gift,
        "defaults.json": LAUNCHER / "defaults.json",
        "Amadeus.txt": LAUNCHER / "Amadeus.txt",
        "NOTICE.txt": LAUNCHER / "NOTICE.txt",
        "Mono.Cecil.LICENSE.txt": LAUNCHER / "Mono.Cecil.LICENSE.txt",
        "MateEngine-LICENSE.md": ROOT / "LICENSE.md",
    }
    args.output.parent.mkdir(parents=True, exist_ok=True)
    sdk = subprocess.check_output(["dotnet", "--list-sdks"], text=True).splitlines()
    ver = subprocess.check_output(["dotnet", "--version"], text=True).strip()
    base = next(row.partition("[")[2].rstrip("]") for row in sdk if row.startswith(ver + " ["))
    csc = Path(base) / ver / "Roslyn/bincore/csc.dll"
    fx = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319"
    refs = ["mscorlib", "System", "System.Core", "System.Drawing", "System.Windows.Forms",
            "System.Web.Extensions", "System.IO.Compression", "System.IO.Compression.FileSystem"]
    with tempfile.TemporaryDirectory(dir=args.output.parent) as work:
        tmp = Path(work)
        payload = tmp / "payload.zip"
        with ZipFile(payload, "w", ZIP_DEFLATED, compresslevel=6) as z:
            z.writestr("Kurisu.vrm", release_vrm(args.avatar))
            for name, source in resources.items():
                z.write(source, name)
        exe = tmp / "Amadeus.exe"
        subprocess.run(["dotnet", str(csc), "/nologo", "/noconfig", "/nostdlib+",
                        "/target:winexe", "/platform:x64", "/optimize+", "/utf8output",
                        "/codepage:65001", f"/out:{exe}", f"/win32icon:{args.icon}",
                        f"/resource:{payload},Amadeus.Payload",
                        *[f"/reference:{fx / (r + '.dll')}" for r in refs],
                        str(LAUNCHER / "Launcher.cs"), str(LAUNCHER / "Install.cs")], check=True)
        shutil.copy2(exe, args.output)
    print(args.output.name, args.output.stat().st_size, hashlib.sha256(args.output.read_bytes()).hexdigest())


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    for arg in ("avatar", "assemblies", "gift", "icon", "output"):
        cli.add_argument("--" + arg, required=True, type=Path)
    pack(cli.parse_args())
