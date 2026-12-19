'use strict';

// The native host owns all file, process and network access. In a browser
// the UI remains browsable, with native actions explicitly unavailable.
const host = window.chrome?.webview;
const $ = selector => document.querySelector(selector);
const $$ = selector => document.querySelectorAll(selector);
const preview = !host;
let state, completed = null, dismissal = 0, lastNotice = '';
const progress = $('progress');
const sizes = { fp32: 72974321, int8: 39826425 };
const make = (tag, text, cls) => {
  const node = document.createElement(tag);
  if (text !== undefined) node.textContent = text;
  if (cls) node.className = cls;
  return node;
};
const busy = () => ['checking','downloading','starting'].includes(state.phase);
const running = () => state.phase === 'running';
const locked = () => preview || busy() || running();
const getModel = id => state.models.find(m => m.precision === id);
const send = (action, precision) => host?.postMessage({action, ...(precision ? {precision} : {})});

function page(id) {
  for (const section of $$('main section')) section.hidden = section.id !== id;
  for (const item of $$('nav button, .settings')) {
    if (item.dataset.page === id) item.setAttribute('aria-current','page');
    else item.removeAttribute('aria-current');
  }
  document.body.classList.toggle('inner', id !== 'home');
  $('main').scrollTop = 0;
}

function motion(enabled) {
  document.body.classList.toggle('still', enabled);
  $('#motion').setAttribute('aria-checked', String(enabled));
  $('#motion').textContent = enabled ? '已开启' : '已关闭';
  try { localStorage.setItem('reduced', enabled ? '1' : '0'); } catch {}
}
try { motion(localStorage.getItem('reduced') === '1'); } catch { motion(false); }
$('#motion').onclick = () => motion(!document.body.classList.contains('still'));

function notice() {
  const key = [state.phase,state.message].join('|');
  progress.hidden = state.phase !== 'downloading';
  progress.value = state.progress || 0;
  if (key === lastNotice) return;
  lastNotice = key;
  clearTimeout(dismissal);
  $('aside').hidden = !state.message;
  $('aside').classList.toggle('error', state.phase === 'error');
  $('#message').textContent = state.message || '';
  $('#dismiss').textContent = busy() ? '取消' : '×';
  $('#dismiss').setAttribute('aria-label', busy() ? '取消操作' : '关闭提示');
  if (!busy() && state.phase !== 'error') {
    dismissal = setTimeout(() => { $('aside').hidden = true; }, 4200);
  }
}
$('#dismiss').onclick = () => {
  if (busy()) send('stop');
  else $('aside').hidden = true;
};

function drawModels() {
  const node = $('#model-list');
  const key = JSON.stringify([state.models,state.precision,locked()]);
  if (node.dataset.key === key) return;
  node.dataset.key = key;
  node.replaceChildren();
  for (const model of state.models) {
    const id = model.precision, selected = id === state.precision;
    const box = make('div', undefined, 'row'), info = make('div'), tools = make('div', undefined, 'tools');
    box.classList.toggle('invalid', !!model.invalid);
    const title = make('h3', id.toUpperCase());
    title.append(make('small', (model.sizeBytes / 1048576).toFixed(1) + ' MiB · ' +
      (preview ? '预览' : model.installed ? '已就绪' : model.invalid ? '校验失败' : '未下载')));
    info.append(title, make('p', model.invalid
      ? (model.downloadable ? '请重新下载或导入原始文件。' : '请重新导入原始文件。')
      : id === 'fp32' ? '保留完整精度，优先推荐。' : '压缩模型权重，节省约 45% 下载体积。'));
    function action(name, label, unavailable = false) {
      const button = make('button', label);
      button.dataset.action = name;
      button.dataset.model = id;
      button.disabled = locked() || unavailable;
      if (name === 'selectModel') button.setAttribute('aria-pressed', String(selected));
      tools.append(button);
    }
    action('selectModel', selected ? '已选用' : '选用', selected);
    if (model.downloadable) action('download', model.installed || model.invalid ? '重新下载' : '下载');
    action('importModel','导入');
    action('testModel','本机自检',!model.installed);
    box.append(info,tools);
    node.append(box);
  }
}

const time = seconds => [Math.floor(seconds/3600),Math.floor(seconds/60)%60,seconds%60]
  .map(n => String(n).padStart(2,'0')).join(':');
const outcome = run => run.victory ? '通关' : run.abandoned ? '中止' : '战败';

function showRun(run) {
  const report = $('#report');
  if (!run) { report.replaceChildren(); return; }
  const stats = make('dl');
  const values = [
    ['耗时',time(run.seconds)], ['剩余生命',run.hp + ' / ' + run.maxHp], ['到达楼层',run.floor],
    ['击杀精英',run.eliteKills],['击杀小怪',run.monsterKills],['击杀首领',run.bossKills],
    ['获得金币',run.goldGained],['剩余金币',run.gold],['策略决策',run.decisions],
    ['自动操作',run.autoActions],['人工接管',run.interventions],
    ['平均推理耗时',run.decisions && Number.isFinite(run.meanInferenceMs) ? run.meanInferenceMs.toFixed(1) + ' ms' : '—']
  ];
  for (const [name,value] of values) {
    const pair = make('div');
    pair.append(make('dt',name), make('dd',value ?? '—'));
    stats.append(pair);
  }
  const meta = ['铁甲战士','A' + run.ascension, run.practice ? '练习' : '标准',outcome(run),run.modelPrecision?.toUpperCase()];
  report.replaceChildren(make('h3',meta.filter(Boolean).join(' · ')));
  if (run.partial) report.append(make('p','本局仅记录了部分过程，累计数值可能偏低。','note'));
  report.append(stats);
}
function drawHistory() {
  const runs = state.history || [];
  const choices = $('#runs');
  $('#empty').hidden = !!runs.length;
  $('#ledger').hidden = !runs.length;
  if (!runs.length) { completed = null; return; }
  const key = JSON.stringify(runs);
  if (choices.dataset.key === key) return;
  choices.dataset.key = key;
  const first = choices.selectedIndex <= 0;
  choices.replaceChildren();
  for (const run of runs) {
    const stamp = new Date(run.completedUtc).toLocaleString('zh-CN',{hour12:false});
    const option = make('option',stamp + '　A' + run.ascension + ' · ' + outcome(run) + (run.practice ? ' · 练习' : ''));
    option.value = run.completedUtc;
    choices.append(option);
  }
  if (!first && runs.some(r => r.completedUtc === completed)) choices.value = completed;
  choices.onchange = () => {
    completed = choices.value;
    showRun(runs[choices.selectedIndex]);
  };
  choices.onchange();
}

function status(selector, label, tone = '') {
  const el = $(selector);
  el.textContent = label;
  el.dataset.tone = tone;
}
function update(next) {
  if (next?.type !== 'state') return;
  state = next;
  const selected = getModel(state.precision);
  const unavailable = !selected?.installed && !selected?.downloadable;
  const label = busy() ? '取消操作' : running() ? '停止服务' : state.gameRunning ? '重新连接'
    : unavailable && !preview ? '导入模型' : !state.gameFound && !preview ? '选择游戏目录'
    : selected?.invalid ? '修复并启动' : (selected?.installed || preview) ? '启动游戏' : '下载并启动';
  $('#launch strong').textContent = label;
  $('#launch').disabled = preview || !selected;
  $('#launch use').setAttribute('href',running() || busy() ? '#stop' : '#sword');
  $('#hint').textContent = preview ? '浏览器预览 · 请从桌面应用启动' : busy() ? '正在准备本地环境，请稍候'
    : running() ? (state.modConnected ? '助手已连接，切回游戏查看建议'
      : state.handshakeDelayed ? '请在游戏中启用模组并按提示重启' : '等待游戏连接，请保持启动器运行')
    : state.gameRunning ? '只有匹配的已安装 Mod 可以直接重连'
    : unavailable ? '请先导入所选精度的模型文件'
    : selected?.invalid ? '模型校验失败，启动时将重新下载' : '默认只给建议，自动操作由你开启';
  for (const btn of $$('.picker button')) {
    btn.setAttribute('aria-pressed',String(btn.dataset.model === state.precision));
    btn.disabled = locked() || !getModel(btn.dataset.model);
  }
  status('#game-state', preview ? '兼容 v0.115.0' : state.gameRunning ? '游戏运行中' :
    state.gameFound ? '已找到游戏' : '选择游戏目录', state.gameFound ? 'ok' : 'warn');
  status('#model-state',state.precision.toUpperCase() + (preview ? ' 模型' : selected?.installed ? ' 已就绪' : selected?.invalid ? ' 校验失败' : ' 待安装'),
    selected?.installed ? 'ok' : 'warn');
  status('#engine-state',preview ? '界面预览' : state.modConnected ? '助手已连接' :
    state.handshakeDelayed ? '助手未连接' : state.serviceReady ? '服务已就绪' : busy() ? '准备中' : state.phase === 'error' ? '启动异常' : '服务待机',
    state.modConnected ? 'ok' : (state.serviceReady || state.phase === 'error') ? 'warn' : '');
  $('#path').textContent = state.gameDir || '未指定。选择包含 SlayTheSpire2.exe 的文件夹。';
  $('#mod-status').textContent = (state.modInstalled ? '检测到助手。' : '首次启动时会安装助手。') +
    (state.gameRunning || running() ? '修改前请先退出游戏并停止服务。' : '移除后仍保留备份和战报。');
  for (const btn of $$('#settings [data-action]')) {
    const op = btn.dataset.action;
    btn.disabled = op === 'openFolder' ? preview : locked() || state.gameRunning ||
      (op === 'restore' && !state.canRestore) || (op === 'uninstall' && !state.modInstalled);
  }
  $('#runtime-help').disabled = preview;
  drawModels();
  drawHistory();
  notice();
}
$('#launch').onclick = () => {
  const model = getModel(state.precision);
  if (running() || busy()) send('stop');
  else if (!model.installed && !model.downloadable) send('importModel',state.precision);
  else send('launch',state.precision);
};
document.addEventListener('click', e => {
  const b = e.target.closest('button');
  if (!b || b.disabled) return;
  if (b.dataset.page) page(b.dataset.page);
  else if (b.dataset.action) send(b.dataset.action,b.dataset.model);
});
document.addEventListener('keydown', e => {
  if (e.key === 'Escape' && e.target.tagName !== 'SELECT') {
    if (!$('aside').hidden && !busy()) $('aside').hidden = true;
    else page('home');
  }
});
if (host) {
  host.addEventListener('message', e => update(e.data));
  send('status');
} else {
  update({type:'state',precision:'fp32',phase:'idle',models:Object.entries(sizes).map(
    ([precision,sizeBytes]) => ({precision,sizeBytes,downloadable:true}))});
}
