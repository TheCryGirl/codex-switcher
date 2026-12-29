
const path=require("node:path"),fs=require("node:fs"),assert=require('node:assert/strict');
const {chromium}=require("playwright");
(async()=>{
 const browser=await chromium.launch({channel:"chrome",headless:true});
 try{
  const page=await browser.newPage({viewport:{width:824,height:720},colorScheme:"light"});
  const errors=[];page.on('pageerror',e=>errors.push(e.message));
  await page.addInitScript(()=>{
   const bridge={sent:[],addEventListener:(k,f)=>bridge.receive=f,postMessage:msg=>bridge.sent.push(msg)};
   window.chrome=window.chrome||{};window.chrome.webview=bridge;
  });
  await page.goto(require('node:url').pathToFileURL(path.resolve(__dirname,'../build/index.html')).href);
  const n=Math.floor(Date.now()/1000);
  let prefs={count:false,tight:false,tray:true,auto:false};
  const r=(id,active,p)=>({name:id,id,active,mail:'t•••@example.com',plan:'Plus',h:{p,t:p===100?null:n+600},w:{p:70,t:n+360000}});
  const rows=[r('主账号',true,70),r('开发账号',false,100),r('学习账号',false,100)];
  const emit=async (demo=true,kind="report",scheduled=0)=>page.evaluate(d=>window.chrome.webview.receive({data:d}),{demo,kind,prefs,scheduled,report:{rows,stamp:n}});
  const last=()=>page.evaluate(()=>window.chrome.webview.sent.at(-1));
  const click=s=>page.locator(s).first().click({timeout:2500});
  const text=s=>page.locator(s).first().textContent();
  assert.equal((await last()).op,"list");
  // Startup is independent of quota requests, including slow initial loads.
  assert(await page.locator('#settings').isEnabled());
  await click('#settings');assert.deepEqual(await last(),{op:'startupStatus'});
  assert(await page.locator('[data-action=quit]').isDisabled());
  await page.evaluate(()=>window.chrome.webview.receive({data:{kind:'startup',prefs:{tray:true},startup:{enabled:false,locked:false}}}));
  await click('#startup');assert.deepEqual(await last(),{op:'startup',enabled:true});
  await page.evaluate(()=>window.chrome.webview.receive({data:{kind:'startup',prefs:{tray:true},startup:{enabled:true,locked:false}}}));
  await emit();assert(await page.locator('#startup').isChecked());
  assert(await page.locator('[data-action=quit]').isEnabled());await click('[data-action=close]');
  await click('#refresh');await click('#settings');await click('[data-action=close]');
  assert(!await page.locator('dialog').isVisible());await emit();
  assert.equal(await page.title(),'Codex切换器');
  assert.equal(await page.locator('.meter').count(),6);
  assert.deepEqual(await page.locator('nav button').allTextContents(),["刷新","同步起点","设置"]);
  await click('#sync');assert.equal((await last()).op,'refresh');await emit();
  await click('[data-choice="开发账号"]');await click('[data-choice="学习账号"]');
  assert(await page.locator('#commit').isDisabled());await click('#agree');
  await page.screenshot({path:path.resolve(__dirname,'../build/sync-preview.png')});
  await click('#commit');assert.deepEqual((await last()).ids,['开发账号','学习账号']);assert.equal((await last()).confirmed,true);await emit();
  await click('#sync');await emit();await click('[data-choice="主账号"]');await click('[data-action="wait"]');
  assert.equal((await last()).op,'wait');await emit(true,'timer',n+630);assert.equal(await page.locator('#sync').isDisabled(),true);
  await click('#stop');assert.equal((await last()).op,'cancel');await emit(true,'timer');
  const startup=page.getByRole('switch',{name:'开机自启'});
  const startupState=async(enabled,locked=false,error=null,other=false)=>page.evaluate(d=>window.chrome.webview.receive({data:d}),{
   demo:false,kind:'startup',prefs,scheduled:0,startup:{enabled,locked,other},error
  });
  await click('#settings');
  assert.deepEqual(await last(),{op:'startupStatus'});assert(await startup.isDisabled());
  await startupState(false);assert(!await startup.isChecked());
  await startup.focus();await page.keyboard.press('Space');
  assert.deepEqual(await last(),{op:'startup',enabled:true});assert(await startup.isDisabled());
  await startupState(false,false,'保存失败');assert(!await startup.isChecked());
  assert.equal(await text('#startupHint'),'保存失败');
  await click('#startup');await startupState(true);assert(await startup.isChecked());
  await click('[data-pref="count"]');assert((await last()).count);
  assert.equal((await last()).op,'prefs');assert(!('enabled' in await last()));
  await click('#close');await click('#settings');
  assert.deepEqual(await last(),{op:'startupStatus'});await startupState(true);
  assert(await startup.isChecked());await click('#startup');
  assert.deepEqual(await last(),{op:'startup',enabled:false});await startupState(false);
  await startupState(false,true,'检测到同名快捷方式');assert(await startup.isDisabled());
  await startupState(false,false,null,true);assert((await text('#startupHint')).includes('另一份'));
  await click('#close');await emit();
  await click('#manage');await click('[data-action="rename"]');await page.fill('#alias','自定义');await click('#ok');
  assert.equal((await last()).name,'自定义');await emit();
  await click('#manage');await click('[data-action="remove"]');await click('#ok');assert.equal((await last()).op,'remove');await emit();
  const signal=async(data)=>page.evaluate(d=>window.chrome.webview.receive({data:d}),{demo:false,prefs,scheduled:0,...data});
  const loginProgress=(ticket,phase='waiting')=>signal({ticket,kind:'loginProgress',progress:{
   ticket,phase,seconds:180,canCancel:phase==='waiting',
   url:phase==='waiting'?'https://example.invalid/login?test='+ticket+'&padding='+'a'.repeat(800):null
  }});
  await click('#add');await page.fill('#alias','测试');
  assert.equal(await text('#ok'),'获取登录链接');
  await click('#ok');assert.equal((await last()).op,'add');
  const original=(await last()).ticket;assert(original);
  await loginProgress(original);
  assert(await page.locator('#settings').isEnabled());assert(await page.locator('#add').isDisabled());
  assert((await page.locator('#loginLink').inputValue()).includes(original));
  assert.equal(await page.locator('a').count(),0);
  await click('#copyLogin');assert.deepEqual(await last(),{op:'copyLogin',ticket:original});
  await signal({kind:'loginCopied',ticket:original,error:'复制失败'});assert((await text('#loginCopyHint')).includes('复制失败'));
  await signal({kind:'loginCopied',ticket:original});assert.equal(await text('#copyLogin'),'已复制');
  await signal({kind:'error',ticket:original,error:'登录失败'});
  assert(await page.locator('#add').isEnabled());assert(await page.locator('#refresh').isEnabled());
  assert.equal(await page.locator('#loginLink').inputValue(),'');assert(await page.locator('#loginFlow').isHidden());
  await click('#retryLogin');assert.equal(await page.locator('#alias').inputValue(),'测试');await click('#ok');
  const retry=(await last()).ticket;assert.notEqual(original,retry);await loginProgress(retry);
  await signal({kind:'error',ticket:original,error:'late'});await loginProgress(original);
  assert((await page.locator('#loginLink').inputValue()).includes(retry));
  await page.keyboard.press('Escape');assert.deepEqual(await last(),{op:'cancelLogin',ticket:retry});
  assert.equal(await page.locator('#loginLink').inputValue(),'');await loginProgress(retry);
  assert.equal(await page.locator('#loginLink').inputValue(),'');
  await signal({kind:'error',ticket:retry,error:'已取消登录。'});assert(await page.locator('#add').isEnabled());
  rows[0].temporary=true;rows[0].h=null;rows[1].err='登录未能核验';rows[2].name='<img src=x onerror="alert(1)">';
  await emit(false);assert.equal(await page.locator("img").count(),0);
  assert((await text(".account.active")).includes("未提供"));
  await click('[data-action="renew"]');assert.equal(await text('#ok'),'获取登录链接');await click('#ok');
  assert.equal((await last()).op,'renew');const renewal=(await last()).ticket;await loginProgress(renewal);
  assert((await text('#loginGuide')).includes('原账号'));await click('#cancelLogin');
  assert.deepEqual(await last(),{op:'cancelLogin',ticket:renewal});
  await signal({kind:'error',ticket:renewal,error:'等待超时'});await emit(false);
  await click('[data-action="switch"]');assert.equal(await text('#ok'),'登记并切换');await click('#ok');assert((await last()).saveCurrent);await emit(false);
  await click('#sync');await emit(false);assert(await page.locator('[data-choice="主账号"]').isDisabled());await click('#close');
  for(const width of [380,435,560,720,824,1040]){
   await page.setViewportSize({width,height:720});await page.emulateMedia({colorScheme:width<700?'dark':'light'});
   const oversized=await page.evaluate(()=>document.documentElement.scrollWidth>innerWidth);
   if(oversized)console.log(width,await page.evaluate(()=>[...document.querySelectorAll("*")].filter(a=>a.getBoundingClientRect().right>innerWidth+1).map(x=>[x.tagName,x.className,Math.round(x.getBoundingClientRect().right)]).slice(0,10)));assert(!oversized,'layout overflow: '+width);
   await click('#settings');await startupState(false);
   const fits=await page.evaluate(()=>{
    const d=document.querySelector('dialog'),s=document.querySelector('#startup').getBoundingClientRect();
    return d.scrollWidth<=d.clientWidth+1&&s.left>=0&&s.right<=innerWidth&&s.height>=20;
   });
   assert(fits,'settings overflow: '+width);await click('#close');
   await click('[data-action="renew"]');await click('#ok');const t=(await last()).ticket;
   await loginProgress(t);
   assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth&&document.querySelector('#copyLogin').getBoundingClientRect().right<=innerWidth),'login overflow: '+width);
   await loginProgress(t,'verify');assert.equal(await page.locator('#loginLink').inputValue(),'');
   await emit(false);
  }
  assert.equal(page.context().pages().length,1);
  assert.deepEqual(errors,[]);console.log('UI PASS: settings, startup, manual login, copy failure, cancel, Esc, timeout, retry, stale result, card controls, synchronization, 6 widths');
 }finally{await browser.close()}
})().catch(e=>{console.error(e.message);process.exitCode=1});
