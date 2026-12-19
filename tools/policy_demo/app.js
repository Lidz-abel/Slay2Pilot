'use strict';
const $ = id => document.getElementById(id);
const scenes = window.SLAY_CASES;
const number = i => String(i+1).padStart(2,'0');
const make = (tag, label, cls) => {
  const node = document.createElement(tag);
  if (label != null) node.textContent = label;
  if (cls) node.className = cls;
  return node;
};
const format = v => v > 0 && v < .00005 ? '<0.01%' :
  v > .99995 && v < 1 ? '>99.99%' : (100*v).toFixed(2)+'%';
const winner = p => p.indexOf(Math.max(...p));
let current = scenes[0], pick = null, modes = [], result = null, busy = false, worker;

function notify(text = '', error = false) {
  $('message').textContent = text;
  $('message').classList.toggle('error', error);
}

function controls() {
  $('models').textContent = modes.length ? modes.join(' + ').toUpperCase()+' · CPU' : 'CPU · No model loaded';
  $('models').classList.toggle('ready', modes.length > 0);
  $('choose').textContent = modes.length === 0 ? 'Load model' :
    modes.length === 2 ? 'Clear models' : modes[0] === 'fp32' ? 'Add INT8' : 'Add FP32';
  $('choose').disabled = $('run').disabled = busy;
  $('run').textContent = busy ? 'Working…' : modes.length === 0 ? 'Choose ONNX file' :
    modes.length === 2 ? 'Compare both models' : 'Run '+modes[0].toUpperCase();
  for (const btn of document.querySelectorAll('#scenes button')) {
    btn.setAttribute('aria-pressed', String(btn.dataset.id === current.id));
    btn.disabled = busy;
  }
  $('note').textContent = modes.length ? 'CPU · One thread · Times cover the model call only.' :
    'Files stay on this device. The model runs on your CPU.';
}

function highlight() {
  const choices = Array.from($('choices').children);
  choices.forEach((b,i) => b.setAttribute('aria-pressed', String(i === pick)));
  $('choiceHint').textContent = pick === null ? 'Pick an option to compare' : 'Your pick · '+number(pick);
  if (pick !== null && result) {
    $('choiceHint').textContent += '  ·  '+modes.map(key => key.toUpperCase()+' '+format(result[key].p[pick])).join('  /  ');
  }
  for (const row of $('rankings').querySelectorAll('[data-index]'))
    row.classList.toggle('chosen', Number(row.dataset.index) === pick);
}

function situation(scene) {
  current = scene; pick = null; result = null;
  const h = scene.feeds.header;
  $('stage').textContent = 'Ironclad  ·  A'+scene.feeds.token_features[2]+'  /  Act '+(h[6]+1)+'  /  Floor '+h[7];
  $('title').textContent = scene.title;
  $('context').textContent = scene.context;
  $('hp').textContent = h[8]+' / '+h[9]+' HP';
  $('gold').textContent = h[10]+' gold';
  $('count').textContent = scene.labels.length+(scene.labels.length === 1 ? ' legal move' : ' legal moves');
  $('choices').classList.toggle('long', scene.labels.length > 4);
  $('choices').replaceChildren(...scene.labels.map((text,i) => {
    const button = make('button');
    button.append(make('span', number(i), 'idx'), make('span', text));
    button.onclick = () => { pick = pick === i ? null : i; highlight(); };
    return button;
  }));
  notify(); controls(); refreshResults(); highlight();
}

function refreshResults() {
  $('idle').hidden = !!result;
  $('rankings').hidden = !result;
  $('timer').textContent = '';
  $('rankings').replaceChildren();
  if (!result) {
    $('prompt').textContent = modes.length ? 'What would you choose?' : 'Bring a model';
    $('instructions').textContent = modes.length ?
      'Make a pick or run the policy directly. Each click scores this recorded state on your device.' :
      'Choose the FP32 or INT8 file you downloaded. Load both to compare their decisions.';
    return;
  }
  const both = modes.length === 2;
  const rowClass = both ? 'row two' : 'row';
  const best = modes.map(key => winner(result[key].p));
  const label = i => current.labels[best[i]].replace(/ · [0-9]+$/, '');
  notify(both && best[0] !== best[1] ? 'FP32 favors '+label(0)+'. INT8 favors '+label(1)+'.' :
    (both ? 'Both favor ' : 'First choice · ')+label(0));
  $('timer').textContent = modes.map(key => Math.round(result[key].ms)).join(' / ')+' ms';
  const names = make('div', null, rowClass+' title');
  names.append(make('b',current.labels.length+(current.labels.length === 1 ? ' move' : ' moves')), ...modes.map((key,i) =>
    make('span',key.toUpperCase()+(i === 0 ? ' ↓' : ''),key)));
  const primary = result[modes[0]].p;
  const order = current.labels.map((_,i) => i).sort((a,b) => primary[b]-primary[a]);
  const rows = order.map(i => {
    const row = make('div', null, rowClass);
    row.dataset.index = i;
    row.append(make('b',current.labels[i]));
    for (const [k,key] of modes.entries()) {
      const p = result[key].p[i];
      const value = make('span', format(p), key+(best[k]===i?' best':''));
      value.title = key.toUpperCase()+' · '+(100*p).toFixed(5)+'%';
      row.append(value);
    }
    for (const key of modes) {
      const bar = make('progress',null,key);
      bar.value = result[key].p[i];
      bar.setAttribute('aria-label', key.toUpperCase()+' · '+current.labels[i]);
      row.append(bar);
    }
    return row;
  });
  $('rankings').append(names, ...rows);
  $('rankings').scrollTop = 0;
  highlight();
}

function clearModels() {
  worker?.terminate();
  worker = null; modes = []; result = null; busy = false;
  controls(); notify(); refreshResults();
}

function handleError() {
  clearModels();
  notify('The offline engine could not start. Extract the full folder and reopen in Chrome or Edge.', true);
}

async function request(files) {
  if (busy) return;
  if (files && files.length > 2) return notify('Choose at most two models.', true);
  busy = true; controls();
  notify(files ? 'Verifying the file and preparing the model…' : 'Scoring legal moves…');
  try {
    if (!worker) {
      if (!window.policyWorker) {
        await new Promise((resolve, reject) => {
          const script = make('script');
          script.src = 'runtime/worker.js';
          script.onload = resolve; script.onerror = reject;
          document.head.append(script);
        });
      }
      const url = URL.createObjectURL(new Blob([window.policyWorker],{type:'text/javascript'}));
      worker = new Worker(url);
      URL.revokeObjectURL(url);
      worker.onerror = handleError;
      worker.onmessage = ({data}) => {
        modes = data.modes; busy = false; result = data.results;
        controls(); notify(); refreshResults();
        if (data.error) notify(data.error, true);
      };
    }
    worker.postMessage({files, inputs:files ? null : current.feeds});
  } catch { handleError(); }
}

$('choose').onclick = () => modes.length === 2 ? clearModels() : $('files').click();
$('files').onchange = () => {
  const files = Array.from($('files').files);
  $('files').value = '';
  if (files.length) request(files);
};
$('run').onclick = () => modes.length ? request() : $('files').click();
scenes.forEach((scene,i) => {
  const button = make('button');
  button.append(make('span', number(i)),document.createTextNode(scene.category));
  button.dataset.id = scene.id;
  button.onclick = () => situation(scene);
  $('scenes').append(button);
});
situation(current);
