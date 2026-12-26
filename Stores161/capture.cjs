// Только изолированный Chrome и loopback из RenderLocal. Профиль одноразовый.
const fs=require("node:fs"),path=require("node:path"),os=require("node:os"),{spawn}=require("node:child_process");
const dir=process.argv[2],root=fs.readFileSync(path.join(dir,"url"),"utf8").trim();
if(!/^http:\/\/127\.0\.0\.1:\d+$/.test(root))throw Error("loopback only");
const profile=fs.mkdtempSync(path.join(os.tmpdir(),"stores-ui-"));
let socket;
const chrome=spawn("C:/Program Files/Google/Chrome/Application/chrome.exe",[
  "--headless=new","--no-first-run","--no-default-browser-check","--disable-sync","--disable-background-networking",
  "--disable-component-update","--disable-extensions","--disable-gpu","--disable-features=Translate","--no-proxy-server",
  "--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1",
  "--user-data-dir="+profile,"--remote-debugging-port=0","about:blank"
],{windowsHide:true,stdio:["ignore","ignore","pipe"]});
chrome.stderr.on("data",s=>fs.appendFileSync(path.join(dir,"browser.log"),s));
let pending=new Map(),seq=0,buf="",sessionId;
function receive(data){
 buf+=data;let i;
 while((i=buf.indexOf("\0"))>=0){
  const res=JSON.parse(buf.slice(0,i));buf=buf.slice(i+1);
  if(pending.has(res.id)){const f=pending.get(res.id);pending.delete(res.id);f(res)}
  if(res.method==="Runtime.exceptionThrown"||res.method==="Runtime.consoleAPICalled" && res.params.type==="error")
    fs.appendFileSync(path.join(dir,"errors.log"),JSON.stringify(res.params).slice(0,1000)+"\n");
 }
}
function send(method,params={},session=sessionId){
 return new Promise((ok,fail)=>{
   const id=++seq,timer=setTimeout(()=>fail(Error(method+" timed out")),12000);
   pending.set(id,r=>{clearTimeout(timer);if(r.error)fail(Error(JSON.stringify(r.error)));else ok(r.result)});
   socket.send(JSON.stringify({id,method,params,sessionId:session||undefined}));
 });
}
const sleep=n=>new Promise(r=>setTimeout(r,n));
async function js(expression){
 const r=await send("Runtime.evaluate",{expression,returnByValue:true,awaitPromise:true});
 if(r.exceptionDetails)throw Error(r.exceptionDetails.exception?.description||expression);
 return r.result.value;
}
async function wait(expression){
 for(let i=0;i<100;i++){if(await js(expression))return;await sleep(100)}
 throw Error("not ready "+expression+" "+await js("document.body.innerText.slice(0,300)"));
}
async function shot(name){
 const data=await send("Page.captureScreenshot",{format:"png",fromSurface:true});
 fs.writeFileSync(path.join(dir,name+".png"),Buffer.from(data.data,"base64"));
}
async function size(width,height){
 await send("Emulation.setDeviceMetricsOverride",{width,height,deviceScaleFactor:1,mobile:false});
 await sleep(220);
}
async function click(selector){await js("document.querySelector("+JSON.stringify(selector)+").click()");await sleep(180)}
async function start(){
 const portfile=path.join(profile,"DevToolsActivePort");
 for(let i=0;i<100&&!fs.existsSync(portfile);i++)await sleep(100);
 const [port,url]=fs.readFileSync(portfile,"utf8").trim().split(/\r?\n/);
 socket=new WebSocket("ws://127.0.0.1:"+Number(port)+url);
 socket.onmessage=e=>receive(e.data+"\0");
 await new Promise((ok,fail)=>{socket.onopen=ok;socket.onerror=fail});

 const {targetId}=await send("Target.createTarget",{url:"about:blank"});
 sessionId=(await send("Target.attachToTarget",{targetId,flatten:true})).sessionId;
 await send("Page.enable"); await send("Runtime.enable");await send("Network.enable");
 await send("Emulation.setLocaleOverride",{locale:"ru-RU"});
}
async function go(route,ready,theme="classic:light",density="comfortable"){
 for(const [name,value] of [["test-theme",theme],["test-density",density]])await send("Network.setCookie",{name,value,url:root});
 await send("Page.navigate",{url:root+route});await sleep(350);
 await wait("!!document.querySelector("+JSON.stringify(ready)+")");
 await js("document.fonts.ready.then(()=>true)");await sleep(350);
}
const scenarios=[
 ["card","/Store?id=42",".store-ok"],["bank","/Store?id=2",".store-ok"],
 ["search","/Search",".store-expand"],["plan","/StoreOrder?id=1&selected=2,4,7,9,10,12,16,19,21,24,28,30,31,34","tbody tr"],
 ["print","/StorePerson?personId=7","[role=checkbox]"],
 ["new","/Store?id=0",".store-ok"],["bank1","/Store?id=1",".store-ok"],["bank8","/Store?id=8",".store-ok"],
 ["denied","/Store?id=99",".mud-alert"],["planEmpty","/StoreOrder?id=1","tbody tr"],
 ["noAccounts","/StorePerson?personId=99","[role=checkbox]"]
];
const widths=[[1920,1080],[1366,768],[651,800],[650,800],[480,800],[360,800],[320,720]];
const results=[];
function measure(){
 const q=s=>document.querySelector(s),all=s=>[...document.querySelectorAll(s)];
 function rect(el){const r=el.getBoundingClientRect();return [r.x,r.y,r.width,r.height].map(Math.round)}
 function info(el){let s=getComputedStyle(el);return [el.className.toString().slice(0,55),...rect(el),
    el.clientWidth,el.scrollWidth,el.clientHeight,el.scrollHeight,s.overflowX,s.overflowY,s.maxHeight,s.flexShrink,s.fontSize]}
 const rows=all('tbody tr').filter(r=>r.querySelector('td'));
 let top=0,bottom=innerHeight;
 if(rows.length){
    for(let p=rows[0].parentElement;p;p=p.parentElement){
      const r=p.getBoundingClientRect();
      if(getComputedStyle(p).overflowY!=="visible"){top=Math.max(top,r.top);bottom=Math.min(bottom,r.top+p.clientHeight)}
    }
    const header=q("thead");
    if(header)top=Math.max(top,header.getBoundingClientRect().bottom);
 }
 const full=rows.filter(el=>{const r=el.getBoundingClientRect();return r.height>1&&r.top>=top-.1&&r.bottom<=bottom+.1}).length;
 const active=document.activeElement;
 return {viewport:[innerWidth,innerHeight],scale:devicePixelRatio,theme:q("[data-clay-theme]")?.dataset.clayTheme,
 density:q("[data-clay-density]")?.dataset.clayDensity,rootWidth:document.documentElement.scrollWidth,
 focus:[active.tagName,active.closest('[class*=store-]')?.className,active.value],full,rows:rows.length,
 bounds:[top,bottom],panels:all(".clay-entity-form-content,.clay-entity-form-toolbar,.store-editor-fields,.store-fields,.clay-search-panel,.clay-search-controls,.store-description,.clay-grid-paginator,tbody tr:first-child,.store-period,.store-plan-actions,.store-print-data").map(info),
 overflow:all("main *").filter(el=>el.clientWidth>1 && el.scrollWidth>el.clientWidth+2 && !el.closest("table") && el.tagName!="INPUT" && el.tagName!="TEXTAREA").map(info).slice(0,15),
 controls:all("main input,main textarea").filter(e=>e.getBoundingClientRect().width>0).map(e=>[...rect(e),e.value.slice(0,50),e.title]).slice(0,22)};
}
async function key(key,code){
 for(const type of ["keyDown","keyUp"])await send("Input.dispatchKeyEvent",{type,key,code:key,windowsVirtualKeyCode:code});
 await sleep(220);
}
async function capture(name,sizes,theme,density){
 for(const [w,h] of sizes){
    await size(w,h);
    const label=name+"-"+w+"-"+theme.split(":")[1]+"-"+density;
    const r=await js("("+measure.toString()+")()");
    if(r.theme!==theme || r.density!==density)throw Error("theme mismatch "+JSON.stringify([r.theme,r.density,theme,density]));
    results.push({label,...r});
    if(process.argv[3]!=="quick" || w===1366)await shot(label);
    fs.writeFileSync(path.join(dir,process.argv[3]==="extra"?"extra.json":"metrics.json"),JSON.stringify(results,null,2));
 }
}
async function extra(){
 await start();await size(1366,768);
 const snap=(name)=>capture(name,[[1366,768],[360,800]],"classic:light","comfortable");
 await go("/Search?StoreSrchManager=7,8&StoreSrchValid=20261226&StoreSrchName=Склад&return=1",".store-expand");
 await click(".clay-search-entry button");await wait("!!document.querySelector('.store-pick')");
 await click(".store-expand");await snap("choice");
 await size(1366,768);await go("/Search?Search=нет",".store-expand");await click(".clay-search-entry button");
 await wait("document.body.innerText.includes('Склады не найдены')");await snap("empty");
 await size(1366,768);await go("/Store?id=0&_StoreType=21&_StoreName="+encodeURIComponent("Демонстрационное название ".repeat(6))+"&_StoreDescription="+encodeURIComponent("Примечание по условиям приёмки. ".repeat(5)),".store-ok");
 await snap("long");
 await size(1366,768);await go("/StoreOrder?id=1&selected=2,4","tbody tr");
 await js("[...document.querySelectorAll('button')].find(x=>x.textContent.trim()==='Исключить').click()");
 await wait("document.body.innerText.includes('Подтвердить исключение')");await snap("confirm");
}
async function keys(){
 await start();await size(1366,768);
 const info={};
 await go("/Store?id=42",".store-ok");
 info.card=await js(`({focus:document.activeElement.id,rows:[...document.querySelectorAll('.store-card label,.store-card input,.store-card textarea')].map(e=>[e.textContent.slice(0,30),e.tagName,e.offsetWidth,e.offsetHeight,Math.round(e.getBoundingClientRect().x),getComputedStyle(e).fontSize])})`);
 await key("Tab",9);info.tab=await js("document.activeElement.closest('.clay-field')?.innerText");
 await go("/Search",".store-expand");
 info.autoSearch=await js("document.activeElement.matches('.clay-search-input input')");
 await key("Enter",13);await wait("!!document.querySelector('[data-store-id]')");
 await click(".store-expand");
 info.filter=await js(`[...document.querySelectorAll('[data-condition]')].map(e=>[e.dataset.condition,e.offsetWidth,e.offsetHeight,e.querySelector('.store-value')?.offsetWidth,e.querySelector('.store-mode')?.title,e.querySelector('.clay-checkbox-label')?.title])`);
 await go("/StorePerson?personId=7","[role=checkbox]");
 for(const i of [5,6,7,8]){await js("document.querySelectorAll('[role=checkbox]')["+i+"].click()");await sleep(230);info['print'+i]=await js(`[...document.querySelectorAll('[data-account]')].map(e=>[e.dataset.account,e.querySelector('[role=checkbox]').getAttribute('aria-checked'),e.querySelector('.store-bank')?.innerText])`)}
 info.sign=await js("document.querySelector('.store-signer')?.innerText");
 await go("/StoreOrder?id=1&selected=2,4","tbody tr");
 await js("document.querySelector('#store-target').focus()");await send("Input.insertText",{text:"0"});await sleep(250);await key("Enter",13);
 await wait("document.querySelector('tbody tr .store-plan-name')?.textContent.includes('02')");
 info.plan=await js("document.querySelector('tbody').innerText.slice(0,170)");
 await shot('plan-enter');
 // Снять локальную правку перед следующей навигацией, не обходя NavigationLock.
 await js("[...document.querySelectorAll('.store-plan-form .clay-form-toolbar button')].find(x=>x.textContent.trim()==='Отмена').click()");
 await wait("document.querySelector('tbody tr .store-plan-name')?.textContent.includes('01')");
 fs.writeFileSync(path.join(dir,"keyboard.json"),JSON.stringify(info,null,2));
 console.log(info.card,info.tab,info.autoSearch,info.plan,info.sign);
}
async function reference(){
 await start();await size(1366,768);
 for(const [name,route,ready] of [
   ["transit","/Store?id=3",".store-ok"],["warehouse","/Store?id=43",".store-ok"],
   ["seven","/Search?StoreSrchFields=Valid,Type,Storage,Name,Keeper,Manager,Resource",".store-expand"],
   ["reports","/StoreOrder?id=1","tbody tr"]]){
    await size(1366,768);await go(route,ready);
    if(name==="seven"){
      await click(".store-expand");await wait("!!document.querySelector('[data-condition=Valid]')");
      console.log(await js("[...document.querySelectorAll('[data-condition]')].map(e=>e.dataset.condition)"));
    }
    await capture(name,[[1920,1080],[1366,768],[360,800]],"classic:light","comfortable");
    if(name==="seven"){
      await size(1366,768);await click(".clay-search-entry button");await wait("!!document.querySelector('[data-store-id]')");
      if(await js("!!document.querySelector('.store-criteria,[aria-label=Фильтры]')"))await click(".store-expand");
      await capture("result",[[1920,1080],[1366,768]],"classic:light","comfortable");
    }
 }
}
async function run(){
 if(process.argv[3]==="reference")return reference();
 if(process.argv[3]==="keys")return keys();
 if(process.argv[3]==="extra")return extra();
 await start();
 const mode=process.argv[3]||"all";
 for(const theme of ["classic:light","classic:dark"])for(const density of ["comfortable","compact","extra-compact"]){
    const base=theme==="classic:light"&&density==="comfortable";
    if(!base && mode!=="all" && mode!=="plan" && mode!=="search")continue;
    for(const [name,route,ready] of scenarios){
       if(mode==="search" && name!=="search")continue;
       if(mode==="plan"&&!["plan","planEmpty"].includes(name))continue;
       if(!base && !["card","bank","search","plan","print"].includes(name))continue;
       if(mode==="quick"&&!["card","bank","search","plan","print"].includes(name))continue;
       await size(1366,768);
       await go(route,ready,theme,density);
       const sizes=mode==="quick"?[[1366,768],[360,800]]:base?widths:[[1920,1080],[1366,768],[650,800],[360,800]];
       const snap=(state=name,ws=sizes)=>capture(state,ws,theme,density);
       if(name==="search"){
         console.log("Search initial focus",await js("document.activeElement.matches('.clay-search-input input')"));
         await js("document.querySelector('.clay-search-input input').focus()");
         await key("Enter",13);
         await wait("!!document.querySelector('[data-store-id]')");
         await snap("collapsed");
         await size(1366,768);
         await click(".store-expand");
         await wait("document.querySelectorAll('[data-condition]').length===15");
         await snap();
         if(base){
           await size(1366,768);
           await click(".store-setup");await wait("!!document.querySelector('.store-cancel')");await snap("setup",[[1366,768],[360,800]]);
         }
       }else if(name==="print"){
         for(const i of [0,1,2,3,4,7,8])await js("document.querySelectorAll('[role=checkbox]')["+i+"].click()");
         await sleep(400);await wait("document.body.innerText.includes('Генеральный директор') && document.body.innerText.includes('Евро')");
         await snap();
         await size(1366,768);
         await js("[...document.querySelectorAll('button')].find(x=>x.textContent.trim()==='English').click()");
         await sleep(300);
         await snap("english",[[1366,768],[360,800]]);
         if(base)for(const i of [5,6]){
           await size(1366,768);await js("document.querySelectorAll('[role=checkbox]')["+i+"].click()");await sleep(250);await snap("account"+i,[[1366,768]]);
         }
       }else{
         await snap();
         if(name==="card"&&base){
            await size(1366,768); await key("Tab",9);
            console.log("Tab destination",await js("document.activeElement.outerHTML.slice(0,130)"));
         }
       }
       console.log(theme,density,name,results.length);
    }
 }
}
run().catch(async e=>{console.error(e);if(socket)await shot("failed").catch(()=>{});process.exitCode=1})
 .finally(async()=>{if(socket)await send("Browser.close",{},null).catch(()=>{});else chrome.kill()});
