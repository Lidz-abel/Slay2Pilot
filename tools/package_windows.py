"""Assemble checked public and owner-only Windows release assets from local builds."""

from __future__ import annotations

import argparse
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import re
import shutil
from tempfile import TemporaryDirectory
import zipfile

ROOT = Path(__file__).resolve().parents[1]
TAG = "v1.0.0-rc.6"
DOWNLOAD = f"https://github.com/Lidz-abel/Slay2Pilot/releases/download/{TAG}/"
APP_ZIP = f"Slay2Pilot-{TAG}-win-x64.zip"
MOD_ZIP = f"Slay2Pilot-{TAG}-mod.zip"
OWNER_ZIP = f"Slay2Pilot-{TAG}-owner-win-x64.zip"
CATALOGS = {"vocab.txt", "aliases.txt", "no_downside_relics.txt"}
MOD_FILES = {
    "StsLabMod.dll", "StsLabMod.json", "bridge-config.json", "LICENSE-AlphaDefect.txt",
    "NOTICE-AlphaDefect.txt", "LICENSE-STS2MCP.txt", "THIRD_PARTY_NOTICES.txt",
}
HOST_NOTICES = (
    "DotNet/LICENSE.TXT", "DotNet/THIRD-PARTY-NOTICES.TXT", "WindowsDesktop/LICENSE",
    "WebView2/LICENSE.txt", "WebView2/NOTICE.txt",
)
ENGINE_NOTICES = {
    "Microsoft.ML.OnnxRuntime": ("LICENSE", "ThirdPartyNotices.txt", "Privacy.md"),
    "Microsoft.ML.OnnxRuntime.Managed": ("LICENSE.txt", "ThirdPartyNotices.txt", "Privacy.md"),
    "System.Numerics.Tensors": ("LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"),
    "System.Memory": ("LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"),
    "Microsoft.AspNetCore.App.Runtime.win-x64": ("THIRD-PARTY-NOTICES.TXT",),
}
QUICKSTART = """Slay2Pilot · Windows x64

1. 需要 Steam、原版游戏 v0.115.0（5b7e59a8）、Microsoft Edge WebView2 Runtime 和 Microsoft Visual C++ v14 x64 运行库。
2. 完整解压到独立文件夹，关闭游戏，运行 Slay2Pilot.exe。无需另装 Python、.NET 或显卡驱动。
3. 已内置 INT8 轻量模型。可直接进行本机自检，也可在「模型」中选装 FP32。首次接入游戏需要联网获取匹配的词表。
4. 从助手启动游戏，允许加载 Slay2Pilot 模组。选择单人铁甲战士，等待面板显示已连接。
5. 默认仅提供建议。单步执行一次，自动可连续执行。按 Esc 暂停，F8 仅隐藏面板。
6. 如需一次性 A10 练习，请在主菜单开启。练习局不保存，不解锁进阶。

请保留 Slay2Pilot.exe 旁边的 WebView2Loader.dll 和 runtimes 子目录，不要从压缩包内直接运行。
打开「模型」页，点击已安装模型的「本机自检」即可离线验证推理。自检无需启动 Steam。
若提示缺少 Visual C++ 运行库，请从「指南」打开微软页面，安装或修复 x64 版本。

模型离线导入位置为解压目录的 models 文件夹，或在界面中选择对应 ONNX 文件。
词表离线导入位置为 mod\\StsLabMod，所需文件为 vocab.txt、aliases.txt 和 no_downside_relics.txt。
说明与依赖来源见 https://github.com/Lidz-abel/Slay2Pilot/tree/main/mod
"""
MOD_GUIDE = """Slay2Pilot · Mod component

Close the game and put StsLabMod under the matching launcher's mod folder.
Start Slay2Pilot.exe to bind the model, prepare the catalogs and install the mod.
This archive alone cannot provide recommendations.
https://github.com/Lidz-abel/Slay2Pilot/tree/main/mod
"""


def require(condition, message):
    if not condition:
        raise ValueError(message)


def file(base: Path, name: str) -> Path:
    """Resolve an explicitly selected file, refusing links and Windows path tricks."""
    parts = name.split("/")
    require(all(re.fullmatch(r"[A-Za-z0-9_-][A-Za-z0-9_.-]*", p) and not p.endswith(".")
                for p in parts), f"Unsafe file name {name!r}")
    path = base.joinpath(*parts)
    require(path.is_file() and path.stat().st_size and path.resolve() == path.absolute(),
            f"Missing, empty or linked input {path}")
    return path


def digest(path: Path) -> str:
    sha = hashlib.sha256()
    with path.open("rb") as source:
        for block in iter(lambda: source.read(1024 * 1024), b""):
            sha.update(block)
    return sha.hexdigest()


def read(path: Path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def runtime(folder: Path, app: str) -> tuple[dict, dict]:
    """Use the .NET dependency graph instead of copying an entire publish folder."""
    files = {app + ext: file(folder, app + ext) for ext in (".exe", ".deps.json", ".runtimeconfig.json")}
    deps = read(files[app + ".deps.json"])
    target = deps["runtimeTarget"]["name"]
    require(target.endswith("/win-x64"), f"Wrong runtime target for {app}")
    packages = deps["targets"][target]
    for package in packages.values():
        for kind in ("runtime", "native"):
            for item in package.get(kind, {}):
                name = PurePosixPath(item).name
                if not name.lower().endswith((".dll", ".exe")):
                    continue
                if app == "Slay2Pilot" and name == "WebView2Loader.dll":
                    # Publish can use a flat layout, the SDK RID layout, or both.
                    # Keep one identical x64 loader in both supported lookup locations.
                    nested = "runtimes/win-x64/native/WebView2Loader.dll"
                    loader = file(folder, nested if (folder / nested).exists() else name)
                    if (folder / name).exists():
                        require(digest(file(folder, name)) == digest(loader), "Conflicting WebView2Loader.dll copies")
                    files[name] = files[nested] = loader
                else:
                    files[name] = file(folder, name)
    required = {"coreclr.dll", "hostfxr.dll", app + ".dll"}
    if app == "Slay2Pilot":
        required.update({"WebView2Loader.dll", "runtimes/win-x64/native/WebView2Loader.dll",
                         "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.Wpf.dll"})
        for dll in list(files):
            localized = "zh-Hans/" + dll[:-4] + ".resources.dll"
            if dll.endswith(".dll") and (folder / localized).exists():
                files[localized] = file(folder, localized)
        for notice in HOST_NOTICES:
            files["notices/" + notice] = file(folder, "notices/" + notice)
    else:
        required.update({"onnxruntime.dll", "Microsoft.ML.OnnxRuntime.dll"})
        static = app + ".staticwebassets.endpoints.json"
        if (folder / static).exists():
            files[static] = file(folder, static)
    require(required <= files.keys(), f"Missing Windows dependencies {required - files.keys()}")
    for key in (app + ".exe", app + ".dll"):
        with files[key].open("rb") as binary:
            require(binary.read(2) == b"MZ", f"Expected Windows binary {key}")
    versions = dict(name.removeprefix("runtimepack.").rsplit("/", 1) for name in packages)
    return files, versions


# Refresh the published WebView from source. Explicit names also keep screenshots,
# scratch files and browser profiles out of the release.
FRONTEND = {"index.html", "style.css", "app.js", "art/ascent.png", "art/sigil.svg",
            "fonts/Cinzel.ttf", "fonts/Cinzel-LICENSE.txt"}


def mod_payload(root: Path, owner: bool) -> dict:
    stage = root / "artifacts/mod" / ("" if owner else "public")
    expected = MOD_FILES | (CATALOGS if owner else set())
    receipt = read(file(stage, "checksums.json"))
    require(receipt.keys() == expected, "Unexpected mod manifest")
    files = {name: file(stage, "StsLabMod/" + name) for name in expected}
    for name, path in files.items():
        require(digest(path) == receipt[name], f"Mod checksum mismatch {name}")
    for name in ("StsLabMod.json", "bridge-config.json"):
        require(read(files[name]) == read(file(root, "mod/" + name)), f"Stale mod settings {name}")
    return files


def models(folder: Path, config: dict) -> tuple[bytes, dict]:
    metadata = read(file(folder, "models.json"))
    expected = {"character": "IRONCLAD", "weights": "ema", "game_version": "v0.115.0",
                "training_game_version": "v0.114.0", "mode": "run", "obs_format": "29",
                "checkpoint_version": "9799", "checkpoint_sha256": config["checkpoint_sha256"],
                "vocab_sha256": config["vocab_sha256"]}
    require(all(metadata[k] == v for k, v in expected.items()), "Incompatible model provenance")
    for key, length in (("upstream_commit", 40), ("catalog_sha256", 64)):
        require(re.fullmatch("[0-9a-f]{%d}" % length, metadata[key]), f"Malformed {key}")
        expected[key] = metadata[key]
    files, rows = {}, []
    for row in sorted(metadata["models"], key=lambda m: m["precision"]):
        precision = row["precision"]
        name = row["file"]
        require(precision in ("fp32", "int8") and name == f"slay2pilot-v9799-{precision}.onnx"
                and name not in files, "Invalid model name or repeated precision")
        path = files[name] = file(folder, name)
        require(path.stat().st_size == row["bytes"] and digest(path) == row["sha256"],
                f"Model size or SHA-256 mismatch {name}")
        item = {key: row[key] for key in ("precision", "file", "bytes", "sha256")}
        if "int8_parameters" in row:
            require(type(row["int8_parameters"]) is int and row["int8_parameters"] >= 0, "Bad INT8 count")
            item["int8_parameters"] = row["int8_parameters"]
        item["url"] = DOWNLOAD + name
        rows.append(item)
    require(len(rows) == 2, "Exactly one FP32 and one INT8 model required")
    return (json.dumps(dict(expected, models=rows), indent=2) + "\n").encode(), files


def archive(path: Path, entries: dict, *, append=False):
    with zipfile.ZipFile(path, "a" if append else "w") as out:
        occupied = {name.casefold() for name in out.namelist()}
        for name, source in sorted(entries.items()):
            require(name.casefold() not in occupied, f"Windows name collision {name}")
            occupied.add(name.casefold())
            info = zipfile.ZipInfo(name, date_time=(1980, 1, 1, 0, 0, 0))
            info.create_system, info.external_attr = 0, 0x20
            payload = source if isinstance(source, bytes) else source.read_bytes()
            out.writestr(info, payload, compress_type=zipfile.ZIP_DEFLATED, compresslevel=6)
    with zipfile.ZipFile(path) as check:
        require(check.testzip() is None, f"ZIP verification failed {path.name}")


def package(root: Path, nuget: Path):
    inputs = root / "artifacts"
    host, host_versions = runtime(inputs / "host/publish", "Slay2Pilot")
    engine, versions = runtime(inputs / "engine/publish", "Slay2Pilot.Engine")
    core = "Microsoft.NETCore.App.Runtime.win-x64"
    require(host_versions[core] == versions[core], "Publish the host and engine with the same .NET SDK")
    for package_name, names in ENGINE_NOTICES.items():
        for name in names:
            host[f"notices/{package_name}/{name}"] = file(
                nuget, f"{package_name.lower()}/{versions[package_name]}/{name}")
    host.update({"frontend/" + name: file(root / "app/frontend", name) for name in FRONTEND})
    host.update({"runtime/" + k: v for k, v in engine.items()})
    mod = mod_payload(root, False)
    private = mod_payload(root, True)
    require(all(digest(mod[k]) == digest(private[k]) for k in mod), "Mod builds differ")
    config = read(mod["bridge-config.json"])
    require(not config["model_sha256"] and config["search_scope"] == "none", "Expected unbound CPU mod")
    for name in CATALOGS:
        require(digest(private[name]) == config[Path(name).stem + "_sha256"], f"Wrong catalog {name}")
    manifest, weights = models(inputs / "model", config)
    host.update({"mod/StsLabMod/" + k: v for k, v in mod.items()})
    host.update({"models/manifest.json": manifest, "START-HERE.txt": QUICKSTART.encode("utf-8-sig")})
    # The public launcher must be able to run an offline diagnostic on first use.
    int8 = "slay2pilot-v9799-int8.onnx"
    host["models/" + int8] = weights[int8]
    forbidden = CATALOGS | {"sts2.dll", "godotsharp.dll", "0harmony.dll", "slaythespire2.exe"}
    require(not any(PurePosixPath(name).name.lower() in forbidden for name in host), "Game data in public ZIP")

    for name, source in host.items():
        if name.startswith(("Slay2Pilot", "runtime/Slay2Pilot", "frontend/", "mod/StsLabMod/StsLabMod")):
            require(not re.search(rb"/(?:user|home|Users)/[^/]+/|[A-Za-z]:\\Users\\|BEGIN [A-Z ]*PRIVATE KEY",
                                  source.read_bytes()), f"Developer data in {name}")

    release = inputs / "release" / TAG
    release.mkdir(parents=True, exist_ok=True)
    require(release.resolve() == release.absolute(), "Release folder cannot be a link")
    with TemporaryDirectory(dir=release, prefix=".stage-") as tmp:
        public, owner = Path(tmp) / "public", Path(tmp) / "private"
        public.mkdir()
        owner.mkdir()
        (public / "manifest.json").write_bytes(manifest)
        for model in json.loads(manifest)["models"]:
            name = model["file"]
            shutil.copyfile(weights[name], public / name)
            require(digest(public / name) == model["sha256"], f"Model copy failed {name}")
        standalone = {"StsLabMod/" + k: v for k, v in mod.items()}
        standalone["README.txt"] = MOD_GUIDE.encode()
        archive(public / MOD_ZIP, standalone)
        archive(public / APP_ZIP, host)
        shutil.copyfile(public / APP_ZIP, owner / OWNER_ZIP)
        extra = {"models/" + k: public / k for k in weights if k != int8}
        extra.update({"mod/StsLabMod/" + k: private[k] for k in CATALOGS})
        archive(owner / OWNER_ZIP, extra, append=True)

        for folder in (public, owner):
            sums = "".join(f"{digest(p)}  {p.name}\n" for p in sorted(folder.iterdir()))
            (folder / "SHA256SUMS").write_bytes(sums.encode())
            target = release / folder.name
            target.mkdir(exist_ok=True)
            require(not target.is_symlink() and all(p.is_file() and not p.is_symlink() and
                    (folder / p.name).exists() for p in target.iterdir()), f"Unexpected output file in {target}")
        for folder in (public, owner):
            target = release / folder.name
            for entry in sorted(folder.iterdir(), key=lambda p: p.name == "SHA256SUMS"):
                entry.replace(target / entry.name)
    return release


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--nuget", type=Path, help="NuGet packages directory used for .NET publishing")
    args = cli.parse_args()
    cache = args.nuget or os.environ.get("NUGET_PACKAGES")
    if not cache:
        assets = read(ROOT / "engine/obj/project.assets.json")
        cache = next(iter(assets["packageFolders"]))
    result = package(ROOT, Path(cache).expanduser().resolve())
    print(f"Release assets ready in {result / 'public'}")
    print(f"Keep {result / 'private'} local. It includes game-derived catalogs.")
