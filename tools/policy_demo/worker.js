// The builder prepends the pinned ORT browser bundle, its in-memory WASM
// payload and the two release digests. Workers never fetch model data.
const sessions = new Map();

async function loadModels(files) {
  const pending = new Map();
  for (const file of files) {
    const spec = modelSpecs.find(row => file.size === row.bytes);
    if (!spec) throw new Error("size");
    const data = new Uint8Array(await file.arrayBuffer());
    const digest = await crypto.subtle.digest('SHA-256', data);
    const hex = Array.from(new Uint8Array(digest), v => v.toString(16).padStart(2, '0')).join('');
    if (hex !== spec.sha256) throw new Error("digest");
    if (!sessions.has(spec.precision)) pending.set(spec.precision, data);
  }
  for (const [mode, data] of pending) {
    const model = await ort.InferenceSession.create(data, {executionProviders: ['wasm']});
    sessions.set(mode, model);
  }
}

async function score(inputs) {
  const tensors = {};
  const [, , n, m] = inputs.header;
  const shapes = {header: [34], tokens: [n,5], token_features: [n,30],
                  candidates: [m,5], candidate_features: [m,20]};
  for (const [name, dims] of Object.entries(shapes)) {
    const values = inputs[name];
    tensors[name] = name.endsWith('_features')
      ? new ort.Tensor('float32', Float32Array.from(values), dims)
      : new ort.Tensor('int64', BigInt64Array.from(values, BigInt), dims);
  }
  const results = {};
  for (const mode of ['fp32', 'int8']) {
    const model = sessions.get(mode);
    if (!model) continue;
    const start = performance.now();
    const output = (await model.run(tensors)).probabilities;
    const ms = performance.now() - start;
    const p = Array.from(output.data);
    output.dispose();
    if (p.length !== m || p.some(v => !(v >= 0 && v <= 1)) ||
        Math.abs(p.reduce((a,b) => a+b, 0) - 1) > 1e-5) throw new Error("output");
    results[mode] = {p, ms};
  }
  for (const tensor of Object.values(tensors)) tensor.dispose();
  return results;
}

self.onmessage = async ({data}) => {
  try {
    if (data.files) await loadModels(data.files);
    const results = data.inputs ? await score(data.inputs) : null;
    self.postMessage({modes: [...sessions.keys()].sort(), results});
  } catch (error) {
    const messages = {
      size: 'Unknown file size. Choose an original Slay2Pilot ONNX file.',
      digest: 'The file failed its SHA-256 check. Download a fresh copy.',
      output: 'The model returned an invalid probability distribution.'
    };
    self.postMessage({modes: [...sessions.keys()].sort(),
      error: messages[error.message] || 'Local inference failed. Try one model in an up-to-date desktop browser.'});
  }
};
