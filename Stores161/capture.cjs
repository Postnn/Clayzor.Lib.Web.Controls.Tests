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
 ["card","/Store?id=42",".store-card-form .clay-form-toolbar-button"],["bank","/Store?id=2",".store-card-form .clay-form-toolbar-button"],
 ["search","/Search",".clay-grid-search input"],["plan","/StoreOrder?id=1&selected=2,4,7,9,10,12,16,19,21,24,28,30,31,34","tbody tr"],
 ["print","/StorePerson?personId=7","[role=checkbox]"],
 ["new","/Store?id=0",".store-card-form .clay-form-toolbar-button"],["bank1","/Store?id=1",".store-card-form .clay-form-toolbar-button"],["bank8","/Store?id=8",".store-card-form .clay-form-toolbar-button"],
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
 await go("/Search?StoreSrchManager=7,8&StoreSrchValid=20261226&StoreSrchName=Склад&return=1",".clay-grid-search input");
 await js("document.querySelector('.clay-grid-search input').focus()");await key("Enter",13);await wait("!!document.querySelector('.store-pick')");
 await click(".clay-grid-filter-badge button");await snap("choice");
 await size(1366,768);await go("/Search?Search=нет",".clay-grid-search input");await js("document.querySelector('.clay-grid-search input').focus()");await key("Enter",13);
 await wait("document.body.innerText.includes('Склады не найдены')");await snap("empty");
 await size(1366,768);await go("/Store?id=0&_StoreType=21&_StoreName="+encodeURIComponent("Демонстрационное название ".repeat(6))+"&_StoreDescription="+encodeURIComponent("Примечание по условиям приёмки. ".repeat(5)),".store-card-form .clay-form-toolbar-button");
 await snap("long");
 await size(1366,768);await go("/StoreOrder?id=1&selected=2,4","tbody tr");
 await js("[...document.querySelectorAll('button')].find(x=>x.textContent.trim()==='Исключить').click()");
 await wait("document.body.innerText.includes('Подтвердить исключение')");await snap("confirm");
}
async function keys(){
 await start();await size(1366,768);
 const info={};
 await go("/Store?id=42",".store-card-form .clay-form-toolbar-button");
 info.card=await js(`({focus:document.activeElement.id,rows:[...document.querySelectorAll('.store-card label,.store-card input,.store-card textarea')].map(e=>[e.textContent.slice(0,30),e.tagName,e.offsetWidth,e.offsetHeight,Math.round(e.getBoundingClientRect().x),getComputedStyle(e).fontSize])})`);
 await key("Tab",9);info.tab=await js("document.activeElement.closest('.clay-field')?.innerText");
 await go("/Search",".clay-grid-search input");
 info.autoSearch=await js("document.activeElement.matches('.clay-grid-search input')");
 await key("Enter",13);await wait("!!document.querySelector('[data-store-id]')");
 await openEditor();
 info.filter=await js("document.querySelector('.clay-filter-dialog').innerText");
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
   ["transit","/Store?id=3",".store-card-form .clay-form-toolbar-button"],["warehouse","/Store?id=43",".store-card-form .clay-form-toolbar-button"],
   ["seven","/Search?StoreSrchFields=Valid,Type,Storage,Name,Keeper,Manager,Resource",".clay-grid-search input"],
   ["reports","/StoreOrder?id=1","tbody tr"]]){
    await size(1366,768);await go(route,ready);
    await capture(name,[[1920,1080],[1366,768],[360,800]],"classic:light","comfortable");
    if(name==="seven"){
      await size(1366,768);await js("document.querySelector('.clay-grid-search input').focus()");await key("Enter",13);await wait("!!document.querySelector('[data-store-id]')");

      await capture("result",[[1920,1080],[1366,768]],"classic:light","comfortable");
    }
 }
}
async function openEditor(){
 if(!await js("!!document.querySelector('.filter-tray-icon')"))await click(".clay-grid-filter-badge button");
 await wait("!!document.querySelector('.filter-tray-icon')");
 await js("document.querySelector('.filter-tray-icon').click()");
 await wait("!!document.querySelector('.clay-filter-dialog')");
 await sleep(350);
}
async function run(){
 if(process.argv[3]==="editor-plan"){
   await start();
   const theme=process.argv[4]||"classic:light",density=process.argv[5]||"comfortable";
   const label=theme.replace(":","-")+"-"+density;
   await size(1366,768);await go("/StoreOrder?id=1&selected=2","tbody tr",theme,density);
   const commands=await js("[...document.querySelectorAll('.clay-form-toolbar-button')].map(b=>b.textContent.trim())");
   if(commands.join("|")!=="OK|Применить|Обновить|Отмена|Закрыть")throw Error("commands "+commands);
   const button=async title=>{await js("[...document.querySelectorAll('button')].find(x=>x.textContent.trim()==="+JSON.stringify(title)+").click()");await sleep(450)};
   const first=()=>js("document.querySelector('.store-plan-name').innerText.trim()");
   await js("document.querySelector('#store-target').focus()");
   await send("Input.insertText",{text:"05"});
   await sleep(350);await button("Обновить");
   await wait("document.activeElement===document.querySelector('#store-target') && document.activeElement.value==='05'");
   await js("document.querySelector('#store-target').select()");
   await key("Backspace",8);
   const original=await first();await button("Выше");const moved=await first();
   if(original===moved)throw Error("move failed");
   await button("Обновить");if(await first()!==moved || await js("!!document.querySelector('.mud-dialog')"))throw Error("lost order");
   await shot(label);await size(390,844);await shot(label+"-narrow");
   await button("Отмена");await wait("!!document.querySelector('.clay-editor-cancel-dialog')");
   await key("Escape",27);await wait("!document.querySelector('.clay-editor-cancel-dialog')");
   if(await first()!==moved)throw Error("lost after Escape");
   await button("Отмена");await button("Отменить мои изменения и загрузить из БД");
   if(await first()!==original)throw Error("reset failed");
   await button("Обновить");
   if(await first()!==original)throw Error("reload failed");
   console.log(label,commands,original,moved,await first());
   return;
 }
 if(process.argv[3]==="feedback"){
   await start();await size(1100,700);
   await go("/Store?id=0","#store-name");
   const button=async title=>{await js("[...document.querySelectorAll('button')].find(x=>x.textContent.trim()==="+JSON.stringify(title)+").click()");await sleep(550)};
   for(const title of ["Применить","OK"]){
     await js("document.querySelector('#store-name').focus()");
     await send("Input.insertText",{text:"А"});
     await sleep(350);await button(title);
     await wait("!!document.querySelector('.store-required-summary') && document.activeElement===document.querySelector('.store-card .clay-select-input')");
     console.log(title,await js("document.querySelector('.store-required-summary').innerText"));
   }
   await shot("validation");
   await click(".store-card .clay-select-button");
   await wait("!!document.querySelector('.clay-select-option')");
   await js("[...document.querySelectorAll('.clay-select-option')].find(x=>x.textContent.trim()==='Склад').click()");
   await wait("!document.querySelector('.store-required-summary') && document.body.innerText.includes('Место хранения')");
   await shot("selected");
   await button("Применить");
   await wait("document.querySelector('.store-required-summary')?.innerText.includes('Место хранения')");
   await button("Обновить");
   await wait("document.body.innerText.includes('Уведомления обновлены') && document.querySelector('#store-name').value==='АА' && !document.querySelector('.mud-dialog')");
   if(await js("!!document.querySelector('.store-required-summary')"))throw Error("unexpected validation on refresh");
   await shot("notices");
   await button("Отмена");
   await button("Вернуть исходные значения");
   await wait("document.querySelector('#store-name').value===''");
   await go("/Store?id=42","#store-name");
   await button("Обновить");
   await wait("document.body.innerText.includes('Карточка обновлена')");
   console.log("clean refresh confirmed");
   return;
 }
 if(process.argv[3]==="cancel"){
   await start();await size(1100,700);
   await go("/Store?id=0","#store-name");
   const button=async title=>{await js("[...document.querySelectorAll('button')].find(x=>x.textContent.trim()==="+JSON.stringify(title)+").click()");await sleep(450)};
   const state=()=>js("[...document.querySelectorAll('.clay-form-toolbar-button')].map(b=>[b.textContent.trim(),b.disabled])");
   console.log("initial",JSON.stringify(await state()));
   await shot("empty");
   await js("document.querySelector('#store-name').focus()");
   await send("Input.insertText",{text:"Черновик"});
   await sleep(350);console.log("modified",JSON.stringify(await state()));await button("Отмена");
   await wait("!!document.querySelector('.clay-editor-cancel-dialog')");
   await shot("cancel");
   await sleep(600);
   console.log("focus",await js("[document.activeElement.textContent,!!document.activeElement.closest('.clay-editor-cancel-dialog')]"));
   await key("Escape",27);await sleep(550);
   if(await js("!!document.querySelector('.clay-editor-cancel-dialog')")){
     throw Error("Escape did not close dialog");
   }
   await wait("!document.querySelector('.clay-editor-cancel-dialog') && document.querySelector('#store-name').value==='Черновик'");
   await button("Обновить");
   if(!await js("!document.querySelector('.mud-dialog') && document.querySelector('#store-name').value==='Черновик'"))throw Error("refresh lost input");
   await shot("refresh");
   await button("Отмена");await wait("!!document.querySelector('.clay-editor-cancel-dialog')");
   await button("Вернуть исходные значения");
   await wait("!document.querySelector('.clay-editor-cancel-dialog') && document.querySelector('#store-name').value===''");
   console.log("reset",JSON.stringify(await state()));
   console.log("Refresh preserved input, cancel reset confirmed");
   return;
 }
 if(process.argv[3]==="required"){
   await start();await size(1100,700);
   for(const theme of [process.argv[4]||"classic:light"]){
     await go("/Store?id=0","#store-name",theme);
     await sleep(450);
     const state=()=>js(`(()=>{
       const fields=[...document.querySelectorAll('.store-card .clay-select-input, #store-name')];
       return {active:document.activeElement.tagName,focus:fields.indexOf(document.activeElement),colors:fields.map(i=>getComputedStyle(i.closest('.mud-input')||i).backgroundColor)};
     })()`);
     console.log(theme,JSON.stringify(await state()));
     await shot(theme.endsWith("light")?"empty":"dark");
     await js("[...document.querySelectorAll('.clay-form-toolbar-button')].find(x=>x.innerText.trim()==='Применить').click()");
     await sleep(350);
     console.log("apply",await js(`({disabled:[...document.querySelectorAll('.clay-form-toolbar-button')].map(x=>x.disabled),borders:[...document.querySelectorAll('.clay-select-input, #store-name')].map(x=>getComputedStyle(x.closest('.mud-input')?.querySelector('fieldset')||x).borderColor),errors:document.querySelectorAll('.mud-input-error,.clay-select-validation').length})`));
     await shot(theme.endsWith("light")?"apply":"apply-dark");
     await js("document.querySelector('#store-name').focus()");
     await send("Input.insertText",{text:"Тест"});
     await sleep(350);console.log("filled",JSON.stringify(await state()));
     await js("document.querySelector('#store-name').select()");
     await key("Backspace",8);
     await sleep(350);console.log("clear",JSON.stringify(await state()));
   }
   return;
 }
 if(process.argv[3]==="cards"){
   await start();await size(1536,864);
   await go("/Search",".clay-grid-search input");
   console.log("gap",await js("document.querySelector('.filter-tray').getBoundingClientRect().top-document.querySelector('.clay-grid-toolbar').getBoundingClientRect().bottom"));
   for(const [name,selector] of [["create",".clay-grid-service-add,.toolbar-add-btn"],["edit",".store-edit"]]){
     if(name==="edit"){
       await send("Input.dispatchMouseEvent",{type:"mouseMoved",x:600,y:50});
       await js("document.querySelector('.clay-grid-search input').focus()");
       await key("Enter",13);
       await wait("!!document.querySelector('[data-store-id]')");
       await sleep(350);await shot("list");
     }
     const point=await js("(()=>{const b=document.querySelector("+JSON.stringify(selector)+").getBoundingClientRect();return {x:b.x+b.width/2,y:b.y+b.height/2}})()");
     await send("Input.dispatchMouseEvent",{type:"mouseMoved",...point});
     await sleep(250);
     for(const type of ["mousePressed","mouseReleased"])await send("Input.dispatchMouseEvent",{type,...point,button:"left",clickCount:1});
     await sleep(1500);
     const target=(await send("Target.getTargets",{},null)).targetInfos.find(t=>t.url.startsWith(root+"/Store?"));
     if(!target){console.log(name,"no child",await js("document.body.innerText.slice(-250)"));continue;}
     const parent=sessionId;
     sessionId=(await send("Target.attachToTarget",{targetId:target.targetId,flatten:true},null)).sessionId;
     console.log(name,new URL(target.url).searchParams.get("id"),await js("document.body.innerText.slice(0,200)"));
     await shot(name);
     if(name==="create"){
       await js("[...document.querySelectorAll('.clay-field')].find(x=>x.innerText.includes('Ресурс')).querySelector('.clay-select-button').click()");
       await wait("!!document.querySelector('.clay-select-option')");
       await shot("resources");
       await click(".clay-select-option");
       await wait("[...document.querySelectorAll('input')].some(x=>x.value.includes('Товары'))");
       await shot("chosen");
     }
     sessionId=parent;
     await send("Target.closeTarget",{targetId:target.targetId},null);
     await sleep(700);
   }
   return;
 }
 if(process.argv[3]==="toolbar"){
   await start();await size(1536,864);
   await go("/Search",".clay-grid-search input");
   await wait("document.querySelectorAll('thead .clay-column-menu').length===14");
   console.log(await js(`({search:document.querySelectorAll('.clay-grid-search input').length,
     focused:document.activeElement.matches('.clay-grid-search input'),
     values:document.querySelectorAll('.clay-vf-icon').length,
     menu:[...document.querySelectorAll('thead .clay-column-menu')].filter(x=>x.offsetWidth>0).length,
     tray:!!document.querySelector('.filter-tray')})`));
   await js("document.querySelector('.clay-grid-search input').focus()");
   await key("Enter",13);
   await wait("!!document.querySelector('[data-store-id]')");
   await sleep(350);await shot("initial");
   await send("Input.insertText",{text:"нет"});
   await wait("document.body.innerText.includes('Склады не найдены')");
   await send("Input.insertText",{text:"а"});
   await wait("!!document.querySelector('[data-store-id]')");
   await sleep(350);await shot("toolbar");
   await js("document.querySelector('.toolbar-batch-btn button,button.toolbar-batch-btn').click()");
   await wait("document.body.innerText.includes('Выгрузка в Excel')");
   await sleep(350);await shot("batch");
   return;
 }
 if(process.argv[3]==="grid"){
   await start();await size(1366,768);
   await go("/Search?StoreActual=20240229",".clay-grid-search input");
   await js("document.querySelector('.clay-grid-search input').focus()");await key("Enter",13);
   await wait("!!document.querySelector('[data-store-id]')");
   await sleep(400);await shot("grid");
   await openEditor();await shot("filter");
   await js("[...document.querySelectorAll('.clay-filter-dialog button')].find(x=>x.textContent.includes('Доп. условие')).click()");
   await wait("[...document.querySelectorAll('.mud-menu-item')].some(x=>x.textContent.includes('Указан IBAN'))");
   await js("[...document.querySelectorAll('.mud-menu-item')].find(x=>x.textContent.includes('Указан IBAN')).click()");
   await wait("document.querySelector('.clay-filter-dialog').innerText.includes('Указан IBAN')");
   await sleep(350);await shot("choice");
   await js("[...document.querySelectorAll('.clay-filter-dialog button')].find(x=>x.textContent.includes('Применить')).click()");
   await wait("!document.querySelector('.clay-filter-dialog') && document.querySelector('.filter-tray')?.innerText.includes('Указан IBAN')");
   await sleep(350);await shot("applied");
   console.log(await js("document.querySelector('.filter-tray').innerText"));
   return;
 }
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
         console.log("Search initial focus",await js("document.activeElement.matches('.clay-grid-search input')"));
         await js("document.querySelector('.clay-grid-search input').focus()");
         await key("Enter",13);
         await wait("!!document.querySelector('[data-store-id]')");
         await snap("collapsed");
         await size(1366,768);
         await openEditor();
         await snap();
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
