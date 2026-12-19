"""Build public and owner-only Slay2Pilot mod payloads from a compatible game and upstream checkout."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess

MOD = Path(__file__).resolve().parent
ROOT = MOD.parent
UPSTREAM = "e7b9e721301563f6058285f637e0052b7708c17e"
LIBS = {
    "sts2.dll": "395dc11003ea6abed934d9ce13cec62c151715b30399a0d7805978a4e3bdbbf0",
    "GodotSharp.dll": "0e4897ecdfb31456a97c7d8028dfb8d7dbdc632e2f73fc9b438d7b266a139289",
    "0Harmony.dll": "ef1898322c9f5c86dc1b0758b272a9c440823b4a41ca9a0b82a3aa6b3d206387",
}
CATALOG = ("vocab", "aliases", "no_downside_relics")


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def build(game, alpha, dotnet):
    cfg = json.loads((MOD / "bridge-config.json").read_text("utf-8"))
    assemblies = game / "data_sts2_windows_x86_64"
    if not assemblies.is_dir():
        assemblies = game
    for name, expected in LIBS.items():
        if digest(assemblies / name) != expected:
            raise ValueError(f"Expected v0.115.0 5b7e59a8 Windows x64 {name}")
    if cfg["game_assembly_sha256"] != LIBS["sts2.dll"]:
        raise ValueError("Incorrect client identity")
    source = alpha / "game-v0.115.0"
    revision = subprocess.check_output(["git", "-C", alpha, "rev-parse", "HEAD"], text=True).strip()
    if revision != UPSTREAM:
        raise ValueError(f"Check out AlphaDefect-Public revision {UPSTREAM}")
    changed = subprocess.check_output(["git", "-C", alpha, "status", "--porcelain", "--", "game-v0.115.0/engine/Sts2Headless"])
    if changed:
        raise ValueError("Use an unmodified upstream encoder checkout")
    payload = {name: MOD / name for name in ("StsLabMod.json", "bridge-config.json")}
    for stem in CATALOG:
        data = source / "engine/catalog" / (stem + ".txt")
        if digest(data) != cfg[stem + "_sha256"]:
            raise ValueError(f"Catalog mismatch: {data.name}. Check out the pinned files with LF line endings.")
        payload[data.name] = data
    for filename in ("LICENSE-AlphaDefect.txt", "NOTICE-AlphaDefect.txt", "LICENSE-STS2MCP.txt", "THIRD_PARTY_NOTICES.txt"):
        payload[filename] = MOD / "notices" / filename

    subprocess.run([dotnet, "build", MOD / "src/StsLabMod.csproj", "-c", "Release", "--nologo",
                    f"-p:AlphaRoot={source}", f"-p:Sts2GameDir={assemblies}"], check=True)
    payload["StsLabMod.dll"] = MOD / "src/bin/Release/net9.0/StsLabMod.dll"
    output = ROOT / "artifacts/mod"
    private_names = {stem + ".txt" for stem in CATALOG}
    for dest, include_catalogs in ((output / "public/StsLabMod", False), (output / "StsLabMod", True)):
        files = {name: src for name, src in payload.items() if include_catalogs or name not in private_names}
        dest.mkdir(parents=True, exist_ok=True)
        if dest.is_symlink() or any(f.is_symlink() or f.name not in files for f in dest.iterdir()):
            raise ValueError(f"Unexpected files in output directory {dest}")
        for filename, path in files.items():
            shutil.copyfile(path, dest / filename)
        receipt = {k: digest(dest / k) for k in sorted(files)}
        (dest.parent / "checksums.json").write_text(json.dumps(receipt, indent=2) + "\n", encoding="utf-8")
        print(f"Built {dest} ({'owner only' if include_catalogs else 'public'})")
    print(f"StsLabMod.dll SHA256 {receipt['StsLabMod.dll']}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game", required=True, type=Path, help="Steam game root or Windows assembly directory")
    parser.add_argument("--alpha", required=True, type=Path, help="Root of the pinned AlphaDefect-Public Git checkout")
    parser.add_argument("--dotnet", default="dotnet", help="Path to dotnet from the .NET 9 SDK")
    args = parser.parse_args()
    build(args.game.resolve(), args.alpha.resolve(), args.dotnet)
