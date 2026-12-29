
'use strict';
const el=id=>document.getElementById(id),all=s=>Array.from(document.querySelectorAll(s)),clock=()=>Math.floor(Date.now()/1000);
const icons={refresh:'M20 11a8 8 0 1 0-2 6M20 4v7h-7',sync:'M4 9a8 8 0 1 1 2 8M12 7v5l3 2M1 11h5m-4 4h4',settings:'M3 7h4m5 0h9M3 17h10m5 0h3M12 7a2.5 2.5 0 1 1-5 0 2.5 2.5 0 1 1 5 0m6 10a2.5 2.5 0 1 1-5 0 2.5 2.5 0 1 1 5 0',switch:'M3 7h17l-4-4M21 17H4l4 4',add:'M12 4v16M4 12h16',manage:'M15 8a4 4 0 1 1-8 0 4 4 0 1 1 8 0M3 21v-2a6 5 0 0 1 6-5h4a6 5 0 0 1 6 5v2M18 5q6 3 0 6m1 3q3 1 3 5',time:'M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0M12 7v5l3 2',close:'M6 6l12 12M6 18 18 6',safe:'M12 2 4 5v6c0 5 4 9 8 11 4-2 8-6 8-11V5L12 2M8.5 12l2.5 2.5 5-5'};
const svg=k=>`<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-linecap="round" stroke-linejoin="round" stroke-width="1.8" aria-hidden="true"><path d="${icons[k]}"/></svg>`;
const esc=x=>String(x??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const pad=n=>String(n).padStart(2,'0');
function time(t,sec=false){const d=new Date(t*1000);return `${d.toDateString()===new Date().toDateString()?'今天':pad(d.getMonth()+1)+'/'+pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}${sec?':'+pad(d.getSeconds()):''}`}
function left(t){let a=Math.max(0,t-clock());return `${Math.floor(a/3600)}:${pad(Math.floor(a/60)%60)}:${pad(a%60)}`}
const button=(op,label,id='',cls='')=>`<button data-action="${op}" data-id="${esc(id)}" class="${cls}">${label}</button>`;
const plan=r=>esc((r.plan||'Codex').replace(/^./,x=>x.toUpperCase()));
let rows=[],active='',busy=false,reading=false,demo=false,scheduled=0,stamp=0,picked=[],prefs={tray:true},after='',page='';
for(const k of ['refresh','sync','settings','close','manage','add'])el(k).insertAdjacentHTML('afterbegin',svg(k));
const dlg=el('dialog'),bridge=window.chrome?.webview;
let login=null,loginSerial=0;
function notice(str='',error=false){
 const box=el('notice');box.hidden=!str;box.classList.remove('has-retry');box.classList.toggle('error',error);box.textContent=str;
}
function post(req){bridge.postMessage(req)}
function loginTimer(){
 if(!login)return;
 // Recheck after resume or a dropped completion event. The host only
 // returns the active ticket or its terminal result, never a new login.
 if(Date.now()>=login.checkAt){
  login.checkAt=Date.now()+5000;
  loginAction('loginStatus');
 }
 if(login.phase!=='waiting')return;
 const remaining=Math.max(0,Math.ceil((login.until-Date.now())/1000));
 el('loginTime').textContent='剩余 '+Math.floor(remaining/60)+':'+pad(remaining%60);
 if(!remaining){el('loginLink').value='';el('loginLinkRow').hidden=true}
}
function loginProgress(p){
 if(!login||p.ticket!==login.ticket||(login.canceling&&p.phase!=='cancel'&&p.canCancel))return;
 const waiting=p.phase==='waiting'&&!!p.url;
 const changed=login.phase!==p.phase;
 login.phase=p.phase;login.until=Date.now()+(p.seconds||0)*1000;
 login.checkAt=Date.now()+(waiting?12000:3000);
 const labels={
  prepare:['正在生成登录链接','正在检查本机登录状态，不会自动打开浏览器。'],
  waiting:[login.op==='renew'?'重新登录':'登录新账号','复制链接，在这台电脑上用你选择的浏览器打开。'+(login.op==='renew'?'请选择原账号和原工作区。':'完成授权后会自动更新账号列表。')],
  verify:['正在核对登录信息','正在确认账号和工作区。'],
  save:['正在保存','已核验身份，正在保存到本机。'],
  refresh:['登录已保存','正在刷新账号额度。'],
  cancel:['正在取消登录','正在关闭本次登录请求。']
 };
 const [title,guide]=labels[p.phase]||labels.prepare;
 el('loginTitle').textContent=title;el('loginGuide').textContent=guide;
 el('loginTime').hidden=!waiting;el('loginLinkRow').hidden=!waiting;
 if(changed||el('loginLink').value!==(p.url||'')){
  el('loginLink').value=waiting?p.url:'';
  el('loginCopyHint').textContent=waiting?(demo?'示例链接，仅用于演示。':'仅供本人使用，请勿分享。登录失败可直接取消。'):'';
  el('loginCopyHint').classList.remove('fail');
  el('copyLogin').textContent='复制登录链接';
 }
 el('cancelLogin').hidden=!p.canCancel;
 el('demoFailure').hidden=el('demoSuccess').hidden=!demo||!waiting;
 el('loginFlow').hidden=false;loginTimer();
 if(dlg.open&&page==='settings')settingsActions();
}
function loginAction(op,options={}){
 if(login)post({op,ticket:login.ticket,...options});
}
function cancelLogin(){
 if(!login||login.canceling||el('cancelLogin').hidden)return;
 login.canceling=true;loginProgress({phase:'cancel',ticket:login.ticket,canCancel:false});
 loginAction('cancelLogin');
}
function finishLogin(){
 const previous=login;login=null;
 el('loginFlow').hidden=true;el('loginLink').value='';
 return previous;
}
function loginFailure(previous,msg){
 const canceled=msg.startsWith('已取消');
 notice(msg,!canceled);
 const box=el('notice'),description=document.createElement('span'),again=document.createElement('button');
 description.textContent=msg;again.textContent='重新获取链接';again.id='retryLogin';
 again.onclick=()=>{
  if(busy)return;
  ask(previous.op,previous.id);
  if(previous.op==='add')el('alias').value=previous.name;
 };
 box.classList.add('has-retry');box.replaceChildren(description,again);
}
el('loginLink').onclick=e=>e.target.select();
el('copyLogin').onclick=()=>loginAction('copyLogin');
el('cancelLogin').onclick=cancelLogin;
el('demoFailure').onclick=()=>loginAction('demoLoginResult',{confirmed:false});
el('demoSuccess').onclick=()=>loginAction('demoLoginResult',{confirmed:true});
document.addEventListener('keydown',e=>{if(e.key==='Escape'&&!dlg.open&&login){e.preventDefault();cancelLogin()}});
window.addEventListener('focus',()=>loginAction('loginStatus'));
function send(op,params={},then=''){
 if(busy)return;
 if(!bridge){notice('请使用 Codex切换器.exe 打开。',true);return}
 dlg.close();busy=true;after=then;reading=op==='list'||(op==='refresh'&&!then);
 if(op==='add'||op==='renew'){
  login={op,id:params.id,name:params.name,ticket:Date.now().toString(36)+'-'+(++loginSerial)};
  params.ticket=login.ticket;notice('');
  loginProgress({phase:'prepare',ticket:login.ticket,canCancel:true});
 }else notice(({list:'正在读取本机账号…',switch:'正在核验、切换并重新打开 Codex…',sync:'正在复查。全部通过后会运行短任务并回读时间…',refresh:'正在查询额度…'})[op]||'正在更新…');
 draw();if(login)el('loginFlow').scrollIntoView({block:'nearest'});
 post({op,active,...params});
}
function period(r,key){
 const a=r[key],ok=a&&Number.isFinite(a.p),low=ok&&a.p<=15,p=ok?Math.max(0,Math.min(100,a.p)):0;
 let info=!ok?'未提供':!a.t?(p===100?'满额 · 时间未定':'未提供时间'):a.t<=clock()?'已到期 · 请刷新':prefs.count?`<span data-left="${a.t}">${left(a.t)}</span> 后重置`:time(a.t)+' 重置';
 const label=key==='h'?'5 小时':'每周';
 return `<div class="meter ${low?'low':''}" style="--color:var(--${low?'gold':key==='h'?'teal':'vio'})"><span class="label">${label}</span><div class="track" ${ok?`role="meter" aria-label="${label}剩余" aria-valuemin="0" aria-valuemax="100" aria-valuenow="${p}"`:''}><i style="width:${p}%"></i></div><strong>${ok?p+'%':'—'}</strong><span class="sub">${info}</span></div>`;
}
function draw(){
 document.body.classList.toggle('compact',!!prefs.tight);el('mode').hidden=!demo;
 el('stamp').innerHTML=svg('time')+(stamp?'更新于 '+time(stamp,true):'尚未刷新');
 el('hint').innerHTML=svg('safe')+(demo?'演示模式 · 使用虚构数据':'登录副本仅在本机加密保存');
 el('count').textContent=rows.length;
 el('cards').innerHTML=rows.map((r,i)=>`<article class="account ${r.active?'active':''}"><div class="row identity"><div class="avatar" style="--color:var(--${r.active?'ink2':i%2?'vio':'soft'})">${esc([...r.name][0])}</div><div class="grow"><div class="row"><strong title="${esc(r.name)}">${esc(r.name)}</strong><span class="badge">${plan(r)}</span></div><div class="sub mask">${esc(r.mail)}</div></div>${r.temporary?button('register','登记当前账号','','switch'):r.active?'<span class="badge on">当前使用</span>':r.err?button('renew','重新登录',r.id,'switch'):`<button class="switch" data-action="switch" data-id="${esc(r.id)}" ${busy||r.err||!active?'disabled':''}>${svg('switch')}切换</button>`}</div>${r.temporary?'<div class="result">当前使用 · 尚未保存到切换器</div>':''}${r.err?`<p class="warn">${esc(r.err)}</p>`:period(r,'h')+period(r,'w')}${r.result||r.until>clock()?`<p class="result">${esc(r.result||'同步保护至 '+time(r.until))}</p>`:''}</article>`).join('')||(!busy?`<section class="account empty">${svg('manage')}<h3>从当前账号开始</h3><p class="sub">先登记这台电脑上已登录的 Codex 账号，再通过官方浏览器登录添加其他账号。</p>${button('register','登记当前账号','','primary')}</section>`:'');
 for(const k of ['refresh','manage','sync','add'])el(k).disabled=busy||(k==='sync'&&(!rows.length||!active||!!scheduled))||(k==='add'&&!active);
 if(busy)all('#cards button').forEach(b=>b.disabled=true);
 el('settings').disabled=busy&&!reading&&!login;
 if(dlg.open&&page==='settings')settingsActions();
 el('refresh').classList.toggle('spinning',busy&&!login);tick();
}
function tick(){
 loginTimer();
 all('[data-left]').forEach(x=>x.textContent=left(Number(x.dataset.left)));
 el('schedule').hidden=!scheduled;
 if(scheduled)el('remain').textContent=`${left(scheduled)} 后复查 · 不会自动发送`;
}
function open(name,title,html){
 page=name;el('title').textContent=title;el('body').innerHTML=html;if(!dlg.open)dlg.showModal();
}
function ask(action,id){
 const r=rows.find(x=>x.id===id),name=r?.name||'',saveCurrent=action==='switch'&&rows.some(x=>x.active&&x.temporary);
 const titles={renew:'重新登录「'+name+'」',switch:'切换到「'+name+'」',remove:'移除「'+name+'」',rename:'修改备注',register:'登记当前账号',add:'添加账号'};
 const copy={renew:'获取新链接后，用你选择的浏览器登录原账号和工作区。核对成功后只更新这个账号的登录副本。',switch:'请先保存工作并结束运行中的任务。确认后将请求退出 Codex，备份原登录、切换身份并重新打开。独立 CLI 或其他切换器仍在使用时会停止操作。',remove:'将移除此账号的本机记录，不注销在线账号。上一次切换的恢复备份会单独保留。',rename:'只修改本机显示名称。',register:'为当前 Codex 登录设置备注。账号副本由 Windows 当前用户加密保存。',add:'填写备注后获取登录链接，在这台电脑上用你选择的浏览器登录。当前账号保持不变。'};
 const named=['register','rename','add'].includes(action);
 open(action,titles[action],`<p class="intro">${demo?'演示操作，不会更改真实登录。':copy[action]}</p>${saveCurrent?'<div class="note">当前登录还未登记。确认后会把它加密保存到列表，方便切换回来。</div>':''}${named?`<input type="text" id="alias" aria-label="账号备注" autocomplete="off" maxlength="24" value="${action==='rename'?esc(name):''}" placeholder="输入账号备注">`:''}<div class="buttons">${button('close','取消')}<button id="ok" class="primary">${action==='add'||action==='renew'?'获取登录链接':named?'保存':action==='remove'?'确认移除':saveCurrent?'登记并切换':'确认切换'}</button></div>`);
 if(named){
  el('alias').select();el('alias').onkeydown=e=>{if(e.key==='Enter'&&!e.isComposing)el('ok').click()};
 }
 el('ok').onclick=()=>{
  let v=named?el('alias').value.trim():'';
  if(named&&!v){el('alias').focus();return}
  send(action,{confirmed:true,id,name:v,saveCurrent});
 };
}
function manage(){
 open('manage','管理账号',rows.map(r=>`<div class="entry"><div class="grow"><b>${esc(r.name)}</b><div class="sub">${esc(r.mail)}</div></div>${r.temporary?'':button('rename','改名',r.id)}${r.active?'<span class="badge on">当前</span>':button('remove','移除',r.id,'delete')}</div>`).join('')+`<div class="buttons">${button('register','登记当前账号')}${active?button('add','添加账号','','primary'):''}</div>`);
}
function settingsActions(){
 for(const b of all('#body [data-action="quit"],#body [data-action="reset"]')){
  b.disabled=busy&&!(b.dataset.action==='quit'&&login);
  if(b.dataset.action==='quit')b.textContent=login?(['save','refresh'].includes(login.phase)?'完成后退出':'取消登录并退出'):'退出程序';
 }
}
function settings(){
 const items=[['tray','关闭窗口后保留在系统托盘'],['auto','每 5 分钟刷新账号额度'],['count','显示重置倒计时'],['tight','紧凑排列']];
 open('settings','设置',`<div class="prefs">
  <label class="entry"><span class="grow"><b>开机自启</b><span class="sub" id="startupHint" role="status">正在检查启动项…</span></span>
   <input id="startup" type="checkbox" role="switch" aria-label="开机自启" aria-describedby="startupHint" disabled></label>
  ${items.map(([k,n])=>`<label class="entry"><span class="grow">${n}</span><input type="checkbox" role="switch" data-pref="${k}" ${prefs[k]?'checked':''}></label>`).join('')}
 </div><p class="minor">关闭窗口时，未完成的操作或等待复查仍会留在托盘。刷新只读取额度，同步需要单独确认。</p>
 <div class="row apart footline"><span class="sub">Codex切换器 0.2.2</span>${button('licenses','组件许可','','bare')}</div><div class="buttons">${demo?button('reset','重置演示'):''}${button('quit',login?'取消登录并退出':'退出程序','','delete')}${button('close','完成','','primary')}</div>`);
 const startup=el('startup');
 startup.onchange=()=>{
  startup.disabled=true;
  el('startupHint').classList.remove('warn');
  el('startupHint').textContent='正在保存…';
  post({op:'startup',enabled:startup.checked});
 };
 all('[data-pref]').forEach(box=>box.onchange=()=>{prefs[box.dataset.pref]=box.checked;draw();post({op:'prefs',...prefs})});
 settingsActions();post({op:'startupStatus'});
}
function showStartup(state,error){
 if(!dlg.open||page!=='settings'||!state)return;
 const box=el('startup'),hint=el('startupHint');
 box.checked=!!state.enabled;box.disabled=!!state.locked;
 hint.classList.toggle('warn',!!error);
 hint.textContent=error||(demo?'演示开关，不更改 Windows 启动项。':state.other?'另一份切换器已设置自启。开启后改用当前程序。':
  '登录 Windows 后在系统托盘运行，不弹出窗口。');
}
function eligibility(r){
 if(r.temporary)return [0,'请先登记'];
 if(r.err||!r.h||!r.w)return [0,'未获得双窗口'];
 if(r.until>clock())return [0,'保护至 '+time(r.until)];
 if(r.w.p<=0)return [0,'周额度已用完'];
 if((r.w.t&&r.w.t<=clock())||(r.h.t&&r.h.t<=clock()))return [0,'已到期 · 请刷新'];
 if(r.h.t>clock()+18180)return [0,'时间异常'];
 if(r.h.p<100||r.h.t&&r.h.t<clock()+17820)return r.h.t?[2,'等到 '+time(r.h.t,true)]:[0,'时间未知'];
 return [1,'满额 · 待确认'];
}
function sync(){
 picked=picked.filter(id=>rows.some(r=>r.id===id&&eligibility(r)[0]));
 open('sync','同步起点',`<p class="intro">选择 1 至 6 个账号。旧窗口要先到期，显示满额也可能是取整结果。</p>${rows.map(r=>{
 let [ok,why]=eligibility(r);
 return `<label class="entry"><input type="checkbox" data-choice="${esc(r.id)}" ${ok?'':'disabled'} ${picked.includes(r.id)?'checked':''}><div class="grow"><b>${esc(r.name)}</b><div class="sub">5 小时 ${r.h?r.h.p+'%':'—'} · 每周 ${r.w?r.w.p+'%':'—'}</div></div><span class="side">${why}</span></label>`;
 }).join('')}<div id="decision"></div>`);
 all('[data-choice]').forEach(x=>x.onchange=()=>{picked=all('[data-choice]:checked').map(x=>x.dataset.choice);decision()});
 decision();
}
function decision(){
 const sel=rows.filter(x=>picked.includes(x.id)),wait=sel.filter(r=>eligibility(r)[0]===2);
 let s=el('decision');
 if(!sel.length||sel.length>6){s.innerHTML='<p class="minor">请勾选 1 至 6 个账号。</p>';return}
 if(wait.length){
  let t=Math.max(...wait.map(r=>r.h.t))+30;
  s.innerHTML=`<div class="note syncinfo">最早一起开始　<b>${time(t,true)}</b></div><p>已留 30 秒余量。先到期的账号请保持空闲，到点只检查额度，仍需确认发送。</p><div class="buttons">${demo?button('fast','模拟到点'):''}${button('wait','到点复查','','primary')}</div>`;
  return;
 }
 s.innerHTML=`<div class="note syncinfo">已选 ${sel.length} 个账号 · 预计下次重置 ${time(clock()+18000)}</div><p>GPT-6 Luna · 低推理。每个账号只请求回复 1。重置时间以服务端为准，失败不补发，5 小时内不重复发送。</p><label class="ack"><input id="agree" type="checkbox">${demo?'我确认使用演示数据，不会发送真实请求。':'我确认这些账号在上轮结束后尚未使用，接受消耗 5 小时及每周额度。'}</label><div class="buttons">${button('close','取消')}<button id="commit" class="primary" disabled>${demo?'模拟同步':'确认发送 '+sel.length+' 次'}</button></div>`;
 el('agree').onchange=()=>el('commit').disabled=!el('agree').checked;
 el('commit').onclick=()=>{if(el('agree').checked)send('sync',{ids:picked,confirmed:true})};
}
el('refresh').onclick=()=>send('refresh');
el('sync').onclick=()=>{picked=[];send('refresh',{},'sync')};
el('settings').onclick=settings;el('manage').onclick=manage;el('add').onclick=()=>ask('add');
el('close').onclick=()=>dlg.close();el('stop').onclick=()=>post({op:'cancel'});
document.addEventListener('click',ev=>{
 const b=ev.target.closest('[data-action]');if(!b||b.disabled)return;
 const {action:a,id}=b.dataset;
 if(a==='close')return dlg.close();
 if(a==='licenses')return post({op:a});
 if(a==='quit'&&login)return post({op:a});
 if(busy)return;
 if(a==='reset')return send('reset');
 if(a==='fast')return send('fast',{ids:picked},'sync');
 if(a==='wait'){dlg.close();return post({op:'wait',ids:picked})}
 if(a==='quit')return post({op:a});
 if(['switch','remove','add','rename','register','renew'].includes(a))ask(a,id);
});
bridge?.addEventListener('message',ev=>{
 const m=ev.data;
 if(m.ticket&&m.ticket!==login?.ticket)return;
 demo=!!m.demo;prefs=m.prefs||prefs;scheduled=m.scheduled||0;
 if(m.kind==='loginProgress')return loginProgress(m.progress);
 if(m.kind==='loginCopied'){
  if(login?.phase!=='waiting')return;
  el('loginCopyHint').classList.toggle('fail',!!m.error);
  el('loginCopyHint').textContent=m.error||(demo?'演示模式未写入剪贴板。':'链接已复制，请在本机浏览器中打开。');
  el('copyLogin').textContent=m.error||demo?'复制登录链接':'已复制';
  if(m.error)el('loginLink').select();
  return;
 }
 if(m.kind==='settings'){if(!el('settings').disabled)settings();return}
 if(m.kind==='startup')return showStartup(m.startup,m.error);
 if(m.kind==='timer')return draw();
 if(m.kind==='tip')return notice(m.error,true);
 if(m.kind==='preferences'){
  if(dlg.open&&page==='settings')all('[data-pref]').forEach(box=>box.checked=!!prefs[box.dataset.pref]);
  return draw();
 }
 let next=after,previous=null;
 if(m.kind==='report'||m.kind==='error'){
  if(login)previous=finishLogin();
  busy=false;reading=false;after='';
 }
 if(m.kind==='error'){
  if(previous)loginFailure(previous,m.error||'登录未完成。');
  else notice(m.error||'请刷新重试。',true);
  draw();return;
 }
 if(!m.report)return;
 rows=m.report.rows||[];active=rows.find(x=>x.active)?.id||'';stamp=m.report.stamp;
 notice(m.report.msg||'');draw();
 if(m.kind==='checked'||next==='sync'||(m.kind==='background'&&dlg.open&&page==='sync'))sync();
});
setInterval(tick,1000);send('list');
