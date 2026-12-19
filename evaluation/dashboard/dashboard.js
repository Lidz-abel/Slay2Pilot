"use strict";
const $ = id => document.getElementById(id);
const data = JSON.parse($("snapshot").textContent);
const {checkpoint: ck, meta, config: cfg, speed, points, rows, gpu, cpu} = data;
const last = points.length - 1, selected = points.findIndex(p => p.selected);
const n = v => v.toLocaleString("en-US"), pct = x => (100*x).toFixed(2) + "%";
const interval = x => x.map(v => (100*v).toFixed(2)).join("–") + "%";
const diff = x => (x >= 0 ? "+" : "") + (100*x).toFixed(2);
const millions = (x, d=1) => (x/1e6).toFixed(d) + "M";
const add = (id, html) => $(id).innerHTML = html;
const clamp = (x, low, high) => Math.min(high, Math.max(low, x));
const date = new Date(meta.frozen_utc).toLocaleDateString("en-US", {dateStyle:"medium", timeZone:"UTC"});
const balanced = cpu.arms[1], panelN = n(balanced.runs);
const settings = speed.settings;
add("edition", "Slay the Spire 2 &nbsp; / &nbsp; Round 13");
add("provenance", `Simulator ${meta.game} · ${date}<br><span>Checkpoint v${ck.version} · EMA</span>`);
add("win-rate", pct(balanced.win_rate));
add("win-caption", `${n(balanced.wins)} / ${panelN} runs &nbsp;·&nbsp; 95% CI ${interval(balanced.wilson_95)}`);
add("uplift", diff(cpu.difference) + " <small>pp</small>");
add("uplift-caption", `${n(cpu.gain)} wins gained, ${n(cpu.loss)} lost vs. direct play`);
add("decisions", millions(meta.training_total_steps));
add("steps-caption", `${last} blocks &nbsp;·&nbsp; Selected at ${millions(ck.total_steps)} decisions`);
add("development-note", `${data.development_n} reused seeds per checkpoint · selection only`);
add("panel-note", `${panelN} matched seeds per comparison`);
const contrasts = [
  [gpu, "Checkpoint · GPU", ["Raw v" + points[0].version, "EMA v" + ck.version]],
  [cpu, "Search · CPU", ["Direct", "With search"]]
];
add("panels", contrasts.map(([test,title,names]) => `
  <div class="panel">
    <div class="row"><h3>${title}</h3><span class="delta">${diff(test.difference)} pp</span></div>
    ${test.arms.map((arm,i) => `<div class="bar"><span>${names[i]}</span>
      <div class="track"><i style="width:${pct(arm.win_rate)}"></i></div>
      <strong>${pct(arm.win_rate)}</strong></div>`).join("")}
  </div>`).join(""));
add("update-note", `${n(rows.length)} updates · ${millions(points[0].steps)} to ${millions(points[last].steps)} decisions`);
const dl = items => items.map(([key,value]) => `<div><dt>${key}</dt><dd>${value}</dd></div>`).join("");
add("parameters", dl([
  ["Policy network", `${cfg.layers} layers · ${cfg.heads} heads · d = ${cfg.d}`],
  ["Learner", `PPO · ${cfg.optimizer.toUpperCase()}${cfg.learner_bf16 ? " · BF16" : ""}`],
  ["Actors × environments", `${cfg.actors} × ${cfg.envs_per_actor}`],
  ["Batch / minibatch", `${n(cfg.batch_steps)} / ${n(cfg.minibatch)}`],
  ["Epochs / clip", `${cfg.epochs} / ${cfg.clip}`],
  ["Learning rate / Muon rate", `${cfg.lr.toExponential(1)} / ${cfg.muon_lr.toExponential(1)}`],
  ["Discount γ / GAE λ", `${cfg.gamma} / ${cfg.lam}`],
  ["Entropy coefficient / target KL", `${cfg.ent_coef} / ${cfg.target_kl}`],
  ["EMA decay",cfg.ema_decay],
  ["Full-run environments",`${cfg.run_fraction*100}%`],
  ["Boss share of combat curriculum",`${cfg.boss_fraction*100}%`],
  ["Block seeds", `${data.seeds[0]}–${data.seeds[last-1]}`]
]));
add("paired-details", contrasts.map(([test,title,names]) => `
  <section class="pair">
    <div class="row"><h4>${title}</h4><span class="delta">${diff(test.difference)} pp</span></div>
    <table aria-label="${title} results"><thead><tr><th>Policy</th><th>Wins</th><th>Win rate</th><th>95% CI</th></tr></thead>
    <tbody>${test.arms.map((arm,i) => `<tr><td>${names[i]}</td><td>${n(arm.wins)} / ${n(arm.runs)}</td>
      <td>${pct(arm.win_rate)}</td><td>${interval(arm.wilson_95)}</td></tr>`).join("")}</tbody></table>
    <p><b>95% CI for gain</b> &nbsp;${test.ci.map(diff).join(" to ")} pp &nbsp;·&nbsp; ${n(test.gain)} wins gained and ${n(test.loss)} lost</p>
  </section>`).join(""));
add("latency", `<table><thead><tr><th>Sample</th><th>Median</th><th>P95</th></tr></thead><tbody>${
  [["Direct · all",speed.fast_ms],["Search policy · all",speed.decision_ms],["Search attempts",speed.search_ms]]
    .map(([label,v]) => `<tr><td>${label}</td><td>${v.p50.toFixed(1)}</td><td>${v.p95.toFixed(1)}</td></tr>`).join("")
  }</tbody></table><dl>${dl([
    ["Search policy decisions",n(speed.decisions)],
    ["Search attempts",n(speed.search_attempts)],
    ["Completed searches",n(speed.completed_searches)],
    ["Changed actions",`${n(speed.changed)} (${pct(speed.changed/speed.search_attempts)})`],
    ["Fallbacks / timeouts",`${n(speed.fallbacks)} / ${n(speed.timeouts)}`],
    ["Total simulations",n(speed.simulations)]
  ])}</dl>`);
add("latency-note", `Search ran on ${pct(speed.search_attempts/speed.decisions)} of decisions. Median latency rose by ${(speed.decision_ms.p50-speed.fast_ms.p50).toFixed(1)} ms, while P95 rose by ${(speed.decision_ms.p95-speed.fast_ms.p95).toFixed(1)} ms. The search policy used up to ${settings.simulations} simulations per Act 3 boss decision with a ${settings.budget_ms/1000} s budget. The CPU benchmark ran ${settings.jobs} jobs with ${settings.workers} workers each and excluded the game UI.`);
add("selection-note", `Round 13 continued from ${millions(points[0].steps)} decisions. The highest development win rate was ${pct(points[selected].ema/data.development_n)} at block ${selected}, compared with ${pct(points[last].ema/data.development_n)} at the end. The GPU comparison measures both additional training and exponential moving average (EMA) weights.`);
add("scope-note", `Both CPU policies use v${ck.version}, so this comparison isolates search. Runs hitting ${n(data.max_actions)} actions counted as losses (${data.capped_development} in development, ${data.capped_confirmation} in confirmation). The results cover one character, difficulty and simulator version. They do not measure live gameplay or player benefit.`);
add("release-id", `Round 13 · ${meta.character} A${meta.ascension} · Observation format v${meta.obs_format}`);
add("digest", `SHA-256 prefixes &nbsp; Model ${ck.sha256.slice(0,12)} &nbsp;·&nbsp; Engine ${meta.engine_sha256.slice(0,12)}`);

// Continuous axes are shared by the evaluation and training charts.
const svg = (tag,attrs,text="") => `<${tag} ${Object.entries(attrs).map(([k,v])=>`${k}="${v}"`).join(" ")}>${text}</${tag}>`;
const line = (x1,y1,x2,y2,stroke,dash="") => svg("line",{x1,y1,x2,y2,stroke,"stroke-dasharray":dash || "none"});
const label = (x,y,text,align="middle",cls="") => svg("text",{x,y,"text-anchor":align,class:cls}, text);
const circle = (x,y,r,fill,stroke="white",width=2) => svg("circle",{cx:x,cy:y,r,fill,stroke,"stroke-width":width});
const path = (coords,stroke,width,extra={}) => svg("path",{d:"M"+coords.join(" L"),stroke,
  "stroke-width":width,"stroke-linejoin":"round","stroke-linecap":"round",fill:"none",...extra});
const ink = "#123d40", green = "#00836c", orange = "#cf683c";
function axes(node,low,high,tickLabel,nticks=4){
  const w=node.clientWidth,h=node.clientHeight,narrow=w<500;
  const left=node.id==="curve" ? 39 : 53, right=w-23, top=node.id==="curve"?32:16, bottom=h-32;
  const start=points[0].steps, end=points[last].steps;
  const x=steps=> left + (steps-start)/(end-start)*(right-left);
  const y=v=> bottom - (v-low)/(high-low)*(bottom-top);
  const xy=(steps,v)=>[+x(steps).toFixed(2),+y(v).toFixed(2)];
  let body="";
  for(let i=0;i<=nticks;i++){
    const v=low+(high-low)*i/nticks;
    body+=line(left,y(v),right,y(v),"#dce6e9",i===0?"":"4 4");
    body+=label(left-9,y(v)+4,tickLabel(v),"end");
  }
  const xticks=narrow ? [start,600e6,end] : [start,500e6,600e6,700e6,end];
  for(const count of xticks) body+=label(x(count),h-7,millions(count,0));
  return {w,h,left,right,top,bottom,x,y,xy,body};
}
function draw(node, grid, marks){
  node.innerHTML=`<svg viewBox="0 0 ${grid.w} ${grid.h}" aria-hidden="true">${grid.body}${marks}<g class="cursor"></g></svg>`;
}
function bindCursor(node,steps,read,defaultIndex){
  let active=defaultIndex;
  node.setAttribute("aria-valuemin",0);
  node.setAttribute("aria-valuemax",steps.length-1);
  function set(i){
    active=clamp(i,0,steps.length-1);
    node.setAttribute("aria-valuenow",active);
    node.setAttribute("aria-valuetext",read(active));
  }
  function inspect(event){
    const px=event.clientX-node.getBoundingClientRect().left;
    let best=0;
    for(let i=1;i<steps.length;i++) if(Math.abs(steps[i]-px)<Math.abs(steps[best]-px)) best=i;
    set(best);
  }
  node.onpointermove=event=>{if(event.pointerType==="mouse") inspect(event)};
  node.onclick=inspect;
  node.onkeydown=event=>{
    const target=({ArrowRight:active+1,ArrowLeft:active-1,Home:0,End:steps.length-1})[event.key];
    if(target!==undefined){event.preventDefault();set(target)}
  };
  set(defaultIndex);
}
function renderCurve(){
  const node=$("curve"), g=axes(node,.3,.7,x=>Math.round(x*100)+"%");
  const ema=points.map(p=>g.xy(p.steps,p.ema/data.development_n));
  const raw=points.filter(p=>p.raw!=null).map(p=>g.xy(p.steps,p.raw/data.development_n));
  const gradient='<defs><linearGradient id="wash" x1="0" y1="0" x2="0" y2="1"><stop stop-color="#25ad87" stop-opacity=".19"/><stop offset="1" stop-color="#25ad87" stop-opacity=".01"/></linearGradient></defs>';
  const xSelected=ema[selected][0];
  const area=path([...ema,[g.right,g.bottom],[g.left,g.bottom]],"none",0,{fill:"url(#wash)"});
  draw(node,g,gradient+area+path(ema,green,3.3)+path(raw,orange,2,{"stroke-dasharray":"6 6"})+
    ema.map(([x,y])=>circle(x,y,4,green,"white",1.6)).join("")+
    raw.map(([x,y])=>svg("rect",{x:x-4.5,y:y-4.5,width:9,height:9,rx:1,fill:orange,stroke:"white","stroke-width":1.4,transform:`rotate(45 ${x} ${y})`})).join("")+
    circle(xSelected,ema[selected][1],8,"none",green,1.5));
  bindCursor(node,ema.map(c=>c[0]),i=>{
    const [x,y]=ema[i], p=points[i], val=pct(p.ema/data.development_n);
    const boxWidth=g.w<500?114:136, start=clamp(x-boxWidth/2,g.left,g.right-boxWidth+12);
    node.querySelector(".cursor").innerHTML=line(x,29,x,g.bottom,"#5e938f","4 4")+
      circle(x,y,5.5,green)+svg("rect",{x:start,y:1,width:boxWidth,height:26,rx:6,fill:ink})+
      label(start+boxWidth/2,18,`v${p.version} · ${val}`,"middle","callout");
    add("reading",`<b>${i===0?"Parent":"Block "+i}${p.selected?" · Selected":""}</b><span>${millions(p.steps,2)} decisions</span>
      <b class="teal">EMA ${val}</b><span>Raw ${p.raw==null?"—":pct(p.raw/data.development_n)}</span>`);
    return $("reading").innerText;
  },selected);
}

const definitions={
  loss_pi:["Policy loss","The clipped PPO objective fluctuates around zero. Compare win rates on the held-out panels to assess policy quality."],
  loss_v:["Value loss","This loss measures errors in the learned value estimates. Spikes can reflect changes in the sampled episodes."],
  entropy:["Entropy","Higher entropy means the policy distributes more probability across its available actions."],
  approx_kl:["Approx. KL",`This estimates the policy change per update. The configured KL target is ${cfg.target_kl}.`],
  clip_frac:["Clip fraction","This is the fraction of probability ratios outside the PPO clipping range."],
  sps:["Throughput","Reported training decisions per second. These samples exclude gaps between training blocks, including evaluation time."]
};
let metric="loss_v";
function renderMetric(){
  const node=$("diagnostic"), col=data.metrics.indexOf(metric)+1;
  node.dataset.current=metric;
  const values=rows.map(r=>r[col]), min=Math.min(...values),max=Math.max(...values);
  const fmt=v=>metric==="sps"?n(Math.round(v)):metric==="clip_frac"?pct(v):v.toFixed(4);
  const tick=v=>metric==="sps"?n(Math.round(v)):metric==="clip_frac"?(v*100).toFixed(1)+"%":v.toFixed(3);
  let sum=0;
  const mean=values.map((v,i)=>{
    sum+=v-(i>=32?values[i-32]:0);
    return sum/Math.min(32,i+1);
  });
  const pad=(max-min)*.05, g=axes(node,min-pad,max+pad,tick);
  const smooth=$("smooth").checked;
  draw(node,g,path(rows.map((r,i)=>g.xy(r[0],values[i])),smooth?"#adcfc8":green,1)+
    (smooth?path(rows.map((r,i)=>g.xy(r[0],mean[i])),green,2.3,{class:"smooth"}):""));
  const median=[...values].sort((a,b)=>a-b)[Math.floor(values.length/2)];
  add("metric-summary",`<span>Min <b>${fmt(min)}</b></span><span>Median <b>${fmt(median)}</b></span><span>Max <b>${fmt(max)}</b></span>`);
  add("metric-help",definitions[metric][1]);
  bindCursor(node,rows.map(r=>g.x(r[0])),i=>{
    const [x,y]=g.xy(rows[i][0],values[i]);
    node.querySelector(".cursor").innerHTML=line(x,g.top,x,g.bottom,"#719692","4 4")+circle(x,y,4.8,green);
    add("metric-value",`<b>${fmt(values[i])}</b><span>${millions(rows[i][0],2)} · v${points[0].version+i+1}</span>`);
    return definitions[metric][0]+" "+$("metric-value").innerText;
  },rows.length-1);
  document.querySelectorAll("[data-metric]").forEach(b=>b.setAttribute("aria-pressed",b.dataset.metric===metric));
}
add("metrics",data.metrics.map(k=>`<button data-metric="${k}">${definitions[k][0]}</button>`).join(""));
$("metrics").onclick=event=>{if(event.target.dataset.metric){metric=event.target.dataset.metric;renderMetric()}};
$("smooth").onchange=renderMetric;
function renderCharts(){renderCurve();renderMetric()}
renderCharts();
// Flex children settle after the first metric readout has been populated.
new ResizeObserver(renderCharts).observe($("diagnostic"));
new ResizeObserver(renderCurve).observe($("curve"));
function highlight(){
  const current= $("evaluation").getBoundingClientRect().top<window.innerHeight*.45 ? "evaluation"
    : $("training").getBoundingClientRect().top<window.innerHeight*.45 ? "training" : "overview";
  document.querySelectorAll("nav a").forEach(a=>a.classList.toggle("active",a.hash==="#"+current));
}
window.addEventListener("scroll",highlight,{passive:true});
highlight();
