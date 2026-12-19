"""Build a single classic worker from verified ONNX Runtime Web bytes."""
import base64
import hashlib
import io
import json
import tarfile
from urllib.request import urlopen

VERSION = "1.31.1"
PACKAGE = f"https://registry.npmjs.org/onnxruntime-web/-/onnxruntime-web-{VERSION}.tgz"
REPO = f"https://raw.githubusercontent.com/microsoft/onnxruntime/v{VERSION}"
INTEGRITY = "5GeH+bWQ+HxM10z7erGlsWqryrwMbSvm/1tkIsKTT48g0fI19VXVVC435t4t7VsPdSQeS7NmuZPXrQ73k82URw=="
NOTICES = {
    "LICENSE": "2f07c72751aed99790b8a4869cf2311df85a860b22ded05fa22803587a48922c",
    "ThirdPartyNotices.txt": "143764b952fdb1a7c69ce653bfba74a7744d6a8a573bfb73e235fba356c83de3",
}


def source(cache, name, url, digest):
    file = cache / name
    if file.is_file():
        data = file.read_bytes()
    else:
        with urlopen(url, timeout=120) as response:
            data = response.read()
    if name in NOTICES:
        actual = hashlib.sha256(data).hexdigest()
    else:
        actual = base64.b64encode(hashlib.sha512(data).digest()).decode()
    if actual != digest:
        raise ValueError(f"Unexpected upstream bytes in {name}")
    if not file.is_file():
        file.write_bytes(data)
    return data


def bundle(out, cache, models, worker):
    cache.mkdir(parents=True, exist_ok=True)
    raw = source(cache, "ort.tgz", PACKAGE, INTEGRITY)
    with tarfile.open(fileobj=io.BytesIO(raw), mode="r:gz") as tar:
        def member(name):
            item = tar.getmember("package/dist/" + name)
            if not item.isfile():
                raise ValueError(name)
            return tar.extractfile(item).read()
        browser = member("ort.wasm.min.js")
        loader = member("ort-wasm-simd-threaded.mjs")
        wasm = member("ort-wasm-simd-threaded.wasm")
    files = {name: source(cache, name, REPO + "/" + name, digest) for name, digest in NOTICES.items()}
    prefix = """/* ONNX Runtime Web 1.31.1, Microsoft Corporation, MIT. See LICENSE and ThirdPartyNotices.txt.
   Original loader and WebAssembly bytes encoded for offline use with file://. */
(() => {
  'use strict';
  const bytes = text => {
    if (Uint8Array.fromBase64) return Uint8Array.fromBase64(text);
    const source = atob(text);
    const result = new Uint8Array(source.length);
    for (let i = 0; i < source.length; ++i) result[i] = source.charCodeAt(i);
    return result;
  };
  const flags = ort.env.wasm;
  flags.numThreads = 1;
  flags.proxy = false;
  const loader = new Blob([bytes('"""
    bootstrap = (prefix.encode() + base64.b64encode(loader) +
        b"')], {type: 'text/javascript'});\n  flags.wasmPaths = {mjs: URL.createObjectURL(loader)};\n  flags.wasmBinary = bytes('" +
        base64.b64encode(wasm) + b"');\n})();\n")
    specs = [{k: model[k] for k in ("precision", "bytes", "sha256")} for model in models]
    source_code = "\n".join((browser.decode(), bootstrap.decode(),
                             "const modelSpecs = " + json.dumps(specs) + ";", worker))
    files["worker.js"] = ("window.policyWorker = " + json.dumps(source_code) + ";\n").encode()
    files["NOTICE.md"] = f"""# ONNX Runtime Web {VERSION}

This offline demonstration uses the Microsoft ONNX Runtime Web CPU backend.
The [original npm package]({PACKAGE}) has integrity `sha512-{INTEGRITY}`.
The original license and third-party notices accompany this runtime.
Their sources are [LICENSE]({REPO}/LICENSE) and [ThirdPartyNotices.txt]({REPO}/ThirdPartyNotices.txt).

The generated worker.js includes the original dist/ort.wasm.min.js bundle.
The Slay2Pilot wrapper sets one CPU thread and supplies the
unchanged bytes of dist/ort-wasm-simd-threaded.mjs and
dist/ort-wasm-simd-threaded.wasm as base64 so a local page can run offline.
Model files remain external. Keep both notices with the runtime.
""".encode()
    out.mkdir(parents=True, exist_ok=True)
    for name, data in sorted(files.items()):
        (out / name).write_bytes(data)
