"""Exercise packaging with synthetic builds and model bytes, without game files."""

import hashlib
import json
from pathlib import Path
import sys
import tempfile
import unittest
from zipfile import ZipFile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from tools import package_windows as pack


def write(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    if isinstance(data, dict):
        data = json.dumps(data).encode()
    path.write_bytes(data)


class ReleaseTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name).resolve()
        self.builds = self.root / "artifacts"
        self.cache = self.root / "cache"
        self.release = self.builds / "release" / pack.TAG
        self.public = self.release / "public"
        self.owner = self.release / "private"
        for app, folder in (("Slay2Pilot", "host"), ("Slay2Pilot.Engine", "engine")):
            directory = self.builds / folder / "publish"
            target = "test/win-x64"
            dlls = {"coreclr.dll", "hostfxr.dll", app + ".dll"}
            packages = {"runtimepack.Microsoft.NETCore.App.Runtime.win-x64/9.0.0": {}}
            if folder == "host":
                dlls.update({"runtimes/win-x64/native/WebView2Loader.dll",
                             "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.Wpf.dll"})
                for notice in pack.HOST_NOTICES:
                    write(directory / "notices" / notice, b"note")
            else:
                dlls.update({"onnxruntime.dll", "Microsoft.ML.OnnxRuntime.dll"})
                for name, notices in pack.ENGINE_NOTICES.items():
                    packages[name + "/1.0"] = {}
                    for notice in notices:
                        write(self.cache / name.lower() / "1.0" / notice, b"note")
            packages[app + "/1"] = {"runtime": {name: {} for name in dlls}}
            write(directory / (app + ".deps.json"),
                  {"runtimeTarget": {"name": target}, "targets": {target: packages}})
            write(directory / (app + ".runtimeconfig.json"), {})
            for filename in dlls | {app + ".exe", "sts2.dll", "old.pdb", "private.key"}:
                write(directory / filename, b"MZexample")
        for name in pack.FRONTEND:
            write(self.root / "app/frontend" / name, b"current")
        write(self.builds / "host/publish/frontend/index.html", b"old")
        catalogs = {n: ("private-" + n).encode() for n in pack.CATALOGS}
        config = {Path(k).stem + "_sha256": hashlib.sha256(v).hexdigest() for k, v in catalogs.items()}
        config.update(checkpoint_sha256="b" * 64, model_sha256="", search_scope="none")
        manifest = {"id": "StsLabMod", "name": "Slay2Pilot"}
        write(self.root / "mod/bridge-config.json", config)
        write(self.root / "mod/StsLabMod.json", manifest)
        for stage in (self.builds / "mod", self.builds / "mod/public"):
            data = {k: b"MZcomponent" for k in pack.MOD_FILES}
            data.update({"bridge-config.json": config, "StsLabMod.json": manifest})
            if stage.name != "public":
                data.update(catalogs)
            for name, payload in data.items():
                write(stage / "StsLabMod" / name, payload)
            write(stage / "checksums.json", {k: pack.digest(stage / "StsLabMod" / k) for k in data})
        models = []
        for kind in ("int8", "fp32"):
            name = f"slay2pilot-v9799-{kind}.onnx"
            payload = kind.encode()
            write(self.builds / "model" / name, payload)
            models.append(dict(file=name, precision=kind, sha256=hashlib.sha256(payload).hexdigest(),
                               bytes=len(payload), url="https://invalid.example", private_tag="private-test"))
        write(self.builds / "model/models.json", dict(
            models=models, checkpoint_sha256=config["checkpoint_sha256"], vocab_sha256=config["vocab_sha256"],
            character="IRONCLAD", weights="ema", game_version="v0.115.0", training_game_version="v0.114.0",
            mode="run", checkpoint_version="9799", obs_format="29", upstream_commit="c" * 40,
            catalog_sha256="d" * 64, private_tag="private-test"))

    def build(self):
        pack.package(self.root, self.cache)

    def test_release_and_reproducibility(self):
        self.build()
        with ZipFile(self.public / pack.APP_ZIP) as public, ZipFile(self.owner / pack.OWNER_ZIP) as owner:
            names = set(public.namelist())
            self.assertLessEqual({"Slay2Pilot.exe", "runtime/Slay2Pilot.Engine.exe", "runtime/onnxruntime.dll",
                                  "mod/StsLabMod/StsLabMod.dll", "models/manifest.json",
                                  "notices/Microsoft.ML.OnnxRuntime/LICENSE", "notices/WebView2/LICENSE.txt"}, names)
            self.assertFalse({Path(n).name for n in names} & (pack.CATALOGS | {"sts2.dll", "private.key", "old.pdb"}))
            bundled = "models/slay2pilot-v9799-int8.onnx"
            self.assertEqual({n for n in names if n.endswith(".onnx")}, {bundled})
            self.assertEqual(public.read(bundled), (self.public / Path(bundled).name).read_bytes())
            for package in (public, owner):
                self.assertEqual(package.read("WebView2Loader.dll"),
                                 package.read("runtimes/win-x64/native/WebView2Loader.dll"))
                self.assertNotIn("runtime/WebView2Loader.dll", package.namelist())
            self.assertEqual(public.read("frontend/index.html"), b"current")
            manifest = public.read("models/manifest.json")
            self.assertEqual(manifest, (self.public / "manifest.json").read_bytes())
            self.assertNotIn(b"private-test", manifest)
            extra = {"mod/StsLabMod/" + k for k in pack.CATALOGS}
            for row in json.loads(manifest)["models"]:
                name = row["file"]
                self.assertEqual(row["url"], pack.DOWNLOAD + name)
                self.assertEqual(row["sha256"], pack.digest(self.public / name))
                self.assertEqual(owner.read("models/" + name), (self.public / name).read_bytes())
                extra.add("models/" + name)
            self.assertEqual(set(owner.namelist()), names | extra)
        with ZipFile(self.public / pack.MOD_ZIP) as archive:
            self.assertEqual(set(archive.namelist()), {"README.txt"} | {"StsLabMod/" + k for k in pack.MOD_FILES})
        before = {p: p.read_bytes() for p in self.release.glob("*/SHA256SUMS")}
        self.assertEqual(len(before), 2)
        self.build()
        for path, data in before.items():
            self.assertEqual(path.read_bytes(), data)
            for line in data.decode().splitlines():
                sha, name = line.split("  ")
                self.assertEqual(pack.digest(path.parent / name), sha)

    def test_flat_webview_publish(self):
        publish = self.builds / "host/publish"
        (publish / "runtimes/win-x64/native/WebView2Loader.dll").rename(publish / "WebView2Loader.dll")
        self.build()
        with ZipFile(self.public / pack.APP_ZIP) as z:
            self.assertEqual(z.read("WebView2Loader.dll"), b"MZexample")
            self.assertEqual(z.read("runtimes/win-x64/native/WebView2Loader.dll"), b"MZexample")

    def test_absent_or_conflicting_webview_loader(self):
        publish = self.builds / "host/publish"
        (publish / "WebView2Loader.dll").write_bytes(b"MZstale")
        with self.assertRaisesRegex(ValueError, "Conflicting WebView2Loader"):
            self.build()
        (publish / "WebView2Loader.dll").unlink()
        (publish / "runtimes/win-x64/native/WebView2Loader.dll").unlink()
        with self.assertRaisesRegex(ValueError, "WebView2Loader.dll"):
            self.build()

    def test_corrupt_model_keeps_last_release(self):
        self.build()
        path = self.public / "SHA256SUMS"
        original = path.read_bytes()
        write(self.builds / "model/slay2pilot-v9799-int8.onnx", b"0000")
        with self.assertRaisesRegex(ValueError, "SHA-256"):
            self.build()
        self.assertEqual(path.read_bytes(), original)

    def test_incomplete_frontend(self):
        (self.root / "app/frontend/app.js").unlink()
        with self.assertRaisesRegex(ValueError, "app.js"):
            self.build()

    def test_unknown_mod_content(self):
        path = self.builds / "mod/public/checksums.json"
        write(path, {**pack.read(path), "vocab.txt": "0" * 64})
        with self.assertRaisesRegex(ValueError, "manifest"):
            self.build()

    def test_wrong_catalog(self):
        write(self.builds / "mod/StsLabMod/aliases.txt", b"other catalog")
        with self.assertRaisesRegex(ValueError, "checksum"):
            self.build()

    def test_local_source_path(self):
        write(self.root / "app/frontend/app.js", b"/home/developer/private-work")
        with self.assertRaisesRegex(ValueError, "Developer data"):
            self.build()

    def test_traversal(self):
        for bad in ("../x", "a\\b", "C:/test", "/absolute"):
            with self.subTest(bad=bad), self.assertRaisesRegex(ValueError, "Unsafe"):
                pack.file(self.root, bad)


if __name__ == "__main__":
    unittest.main()
