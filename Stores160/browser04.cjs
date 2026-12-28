// Только изолированный Chrome и loopback из RunFixture. Профиль одноразовый.
const fs=require("node:fs"),path=require("node:path"),os=require("node:os"),{spawn}=require("node:child_process");
const dir=process.argv[2],root=fs.readFileSync(path.join(dir,"url"),"utf8").trim();
if(!/^http:\/\/127\.0\.0\.1:1526[0-9](?:\/virtual)?$/.test(root))throw Error("loopback only");
const profile=fs.mkdtempSync(path.join(os.tmpdir(),"stores04-"));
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
 const r=await send("Runtime.evaluate",{expression,returnByValue:true,awaitPromise:true,userGesture:true});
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
 await sleep(240);
}
async function click(selector){await js("document.querySelector("+JSON.stringify(selector)+").click()");await sleep(180)}
async function start(){
 const portfile=path.join(profile,"DevToolsActivePort");
 for(let i=0;i<100&&!fs.existsSync(portfile);i++)await sleep(100);
 const [port,url]=fs.readFileSync(portfile,"utf8").trim().split(/\r?\n/);
 socket=new WebSocket("ws://127.0.0.1:"+Number(port)+url);
 socket.onmessage=e=>{
   const event=JSON.parse(e.data);
   if(event.method==="Page.javascriptDialogOpening")send("Page.handleJavaScriptDialog",{accept:true},event.sessionId).catch(()=>{});
   receive(e.data+"\0");
 };
 await new Promise((ok,fail)=>{socket.onopen=ok;socket.onerror=fail});

 const {targetId}=await send("Target.createTarget",{url:"about:blank"});
 sessionId=(await send("Target.attachToTarget",{targetId,flatten:true})).sessionId;
 await send("Page.enable"); await send("Runtime.enable");await send("Network.enable");
 await send("Emulation.setLocaleOverride",{locale:"ru-RU"});
}
async function go(route,ready,theme="classic:light",density="comfortable"){
 for(const [name,value] of [["test-theme",theme],["test-density",density]])await send("Network.setCookie",{name,value,url:root});
 const previous=await js("performance.timeOrigin");
 await send("Page.navigate",{url:root+route});
 await wait("performance.timeOrigin!=="+previous+" && document.readyState==='complete'");
 await sleep(350);
 await wait("!!document.querySelector("+JSON.stringify(ready)+")");
 await js("document.fonts.ready.then(()=>true)");await sleep(270);
}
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
 overflow:all("body *").filter(el=>el.clientWidth>1 && el.scrollWidth>el.clientWidth+2 && !el.closest("table") && el.tagName!="INPUT" && el.tagName!="TEXTAREA").map(info).slice(0,15),
 controls:all("input,textarea").filter(e=>e.getBoundingClientRect().width>0).map(e=>[...rect(e),e.value.slice(0,50),e.title]).slice(0,22)};
}
async function key(key,code){
 for(const type of ["keyDown","keyUp"])await send("Input.dispatchKeyEvent",{type,key,code:key,windowsVirtualKeyCode:code,...(type==="keyDown"&&key==="Enter"?{text:"\r",unmodifiedText:"\r"}:{})});
 await sleep(240);
}

const mode=process.argv[3], records=[];
function record(step,data){
 records.push({step,data});
 fs.writeFileSync(path.join(dir,(mode==="verify167"?process.argv[4]:mode)+".json"),JSON.stringify(records,null,2));
 console.log(step,JSON.stringify(data).slice(0,200));
}
async function hit(selector,label,index=0){
 const point=await js("("+((s,l,i)=>{
   const el=[...document.querySelectorAll(s)].filter(x=>x.getBoundingClientRect().width>0&&(!l||x.innerText.trim()===l))[i];
   if(!el)return null;
   el.scrollIntoView({block:"nearest",inline:"nearest"});
   const r=el.getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2}
 }).toString()+")("+[selector,label||"",index].map(x=>JSON.stringify(x)).join(',')+")");
 if(!point)throw Error("missing "+selector+" "+label);
 await send("Input.dispatchMouseEvent",{type:"mouseMoved",...point});
 for(const type of ["mousePressed","mouseReleased"])await send("Input.dispatchMouseEvent",{type,...point,button:"left",clickCount:1});
 await sleep(220);
}
const button=label=>hit("button",label);
const focus=()=>js("(()=>{let a=document.activeElement;return [a.tagName,a.id.startsWith('mud')?'mud':a.id.slice(0,26),a.className?.toString().slice(0,55),a.closest('.clay-field,.store-row')?.innerText.slice(0,60),a.innerText?.slice(0,40)]})()");
const rows=()=>js("[...document.querySelectorAll('[data-store-id]')].map(e=>Number(e.dataset.storeId))");
const text=()=>js("document.body.innerText.slice(0,480)");
async function events(){return (await fetch(root+"/__events")).json()}
async function replace(s,t){
 await hit(s);
 await send("Input.dispatchKeyEvent",{type:"keyDown",key:"a",code:"KeyA",windowsVirtualKeyCode:65,modifiers:2});
 await send("Input.dispatchKeyEvent",{type:"keyUp",key:"a",code:"KeyA",windowsVirtualKeyCode:65,modifiers:2});
 if(t)await send("Input.insertText",{text:t});else await key("Backspace",8);
 await sleep(240);
}
const search=".clay-grid-search input";
const enter=()=>key("Enter",13);
async function find(){
 await hit(search);await enter();await wait("!!document.querySelector('[data-store-id]')");await sleep(220);
}
const routes=[
 ["search","/Search.aspx?clid=75&StoreManager=7&StoreExcept=91",search],
 ["card","/Store.aspx?id=42","#store-name"],
 ["plan","/StoreOrder.aspx?id=1&selected=2,4,999","tbody tr"],
 ["print","/StorePerson.aspx?clid=75&personId=7","[role=checkbox]"],
 ["bank","/Store.aspx?id=2","#store-iban"],
 ["new","/Store.aspx?id=0&_StoreType=21","#store-name"],
 ["next","/Store.aspx?id=43","#store-name"],
 ["denied","/Store.aspx?id=44",".mud-alert"]
];
async function inspect(){
 const info=await js("("+measure.toString()+")()");
 const extra=await js("("+(()=>{
 const rect=x=>{const r=x.getBoundingClientRect();return [r.left,r.top,r.width,r.height].map(Math.round)};
 const visible=s=>[...document.querySelectorAll(s)].filter(x=>x.getBoundingClientRect().width>1);
 const fields=visible(".store-label,.clay-field-label,.store-print-data [role=checkbox]").map(x=>[x.innerText.trim().slice(0,35),...rect(x)]);
 const actions=visible(".clay-form-toolbar-bar button, .clay-grid-toolbar button,.store-plan-actions button").map(x=>[x.innerText.trim()||x.getAttribute("aria-label")||x.title,...rect(x),x.disabled]);
 const overlap=[];
 for(const a of fields)for(const e of visible(".store-card input,.store-card textarea")){
    const [,x,y,w,h]=a,[X,Y,W,H]=rect(e);
    if(Math.min(x+w,X+W)-Math.max(x,X)>2&&Math.min(y+h,Y+H)-Math.max(y,Y)>2)overlap.push(a[0]);
 }
 return {fields,actions,overlap,rowH:visible("tbody tr").slice(0,3).map(e=>rect(e)[3]),scroll:visible("body *").filter(e=>e.clientHeight>20&&e.scrollHeight>e.clientHeight+2&&["auto","scroll"].includes(getComputedStyle(e).overflowY)).map(e=>[e.className.toString().slice(0,35),e.scrollHeight-e.clientHeight]).slice(0,6),scale:visualViewport.scale};
 }).toString()+")()");
 return {...info,...extra,dpr:await js("devicePixelRatio")};
}
async function visit([name,route,ready],theme,density){
 await go(route,ready,theme,density);
 const first=await focus();
 if(name==="search"||name==="actual")await find();
 if(name==="print"){await hit("[data-print=isName] [role=checkbox]");await hit("[role=checkbox]",null,6)}
 return first;
}
async function matrix(){
 const sizes=[[1920,1080],[1366,768],[1155,800],[651,800],[650,800],[601,800],[600,800],[571,800],[570,800],[461,800],[460,800],[360,800]];
 const list=[];
 for(const theme of ["classic:light","classic:dark"])for(const density of ["comfortable","compact","extra-compact"]){
   for(const route of routes.slice(0,4)){
     const name=route[0];
     await size(1920,1080);
     const initial=await visit(route,theme,density);
     for(const [w,h] of sizes){
       await size(w,h);
       const label=[name,w,theme.split(":")[1],density].join("-");
       const m=await inspect();
       if(m.theme!==theme||m.density!==density||m.viewport[0]!==w||m.dpr!==1)throw Error("metrics "+JSON.stringify([label,m.theme,m.density,m.viewport,m.dpr]));
       await shot(label);
       list.push({label,initial,...m});
       fs.writeFileSync(path.join(dir,"matrix.json"),JSON.stringify(list));
     }
     console.log("matrix",name,theme,density,list.length);
   }
 }
}
async function probes(){
 for(const route of routes){
  const [name,r,ready]=route;
  try {
   await size(1920,1080);
   const initial=await visit(route);
   await shot(mode+"-"+name);
   const state=await js("({path:location.pathname+location.search,base:document.baseURI,body:document.body.innerText.slice(0,160),blazor:typeof Blazor,css:document.querySelector('link[href*=stores-search]')?.sheet!=null,js:typeof storesWindow})");
   await send("Page.reload",{ignoreCache:true});await sleep(650);
   await wait("!!document.querySelector("+JSON.stringify(ready)+")");
   record(name,{initial,state,reload:await js("location.pathname+location.search"),focus:await focus()});
  }catch(e){record(name,{error:e.message});await shot("failed-"+name)}
 }
}
async function run(){
 await start();await size(1920,1080);
 if(mode==="verify167")return require("./verify167.cjs")({record,dir,js,send,shot,size,go,hit,button,focus,wait,sleep,
    replace,enter,key,events,visit,routes,targets,windowAt,closeChild,rows,search,visible,root,attach,find,
    parent:sessionId,select:s=>{sessionId=s},functional});
 if(mode==="probes")return probes();
 if(mode==="matrix")return matrix();
 if(mode==="probe"){
   await go(process.argv[4],process.argv[5]||"body");await sleep(1000);
   record("body",await text());await shot("probe");return;
 }
 return functional();
}
run().catch(async e=>{console.error(e);if(socket)await shot(mode+"-failed").catch(()=>{});process.exitCode=1})
 .finally(async()=>{if(socket)await send("Browser.close",{},null).catch(()=>{});else chrome.kill()});


async function attempt(label,fn){
 try{await fn()}catch(err){
 record(label+"-error",{error:err.message,body:await text()});await shot(label+"-error");
 }
}
const visible=s=>js("!!document.querySelector("+JSON.stringify(s)+")");
const buttons=()=>js("[...document.querySelectorAll('button,.mud-menu-item')].filter(e=>e.getBoundingClientRect().width>0).map(e=>[e.innerText.trim()||e.title||e.ariaLabel,e.disabled]).slice(0,40)");
const gridState=async()=>({rows:await rows(),chips:await js("[...document.querySelectorAll('.filter-chip,.store-description')].map(e=>e.innerText)"),manager:await js("!!document.querySelector('thead [data-col-sql=Manager]')?.getBoundingClientRect().width"),sql:(await events()).filter(x=>x.kind!=="actor").slice(-2),focus:await focus()});
const popText=()=>js("[...document.querySelectorAll('.mud-dialog,.mud-popover-open')].map(x=>x.innerText.slice(0,400))");
async function traceKeys(){
 let state=[await focus()];await key("Tab",9);state.push(await focus());
 for(const type of ["keyDown","keyUp"])await send("Input.dispatchKeyEvent",{type,key:"Tab",code:"Tab",windowsVirtualKeyCode:9,modifiers:8});
 await sleep(220);state.push(await focus());return state;
}
async function functional(){
 const actions={
 async filters(){
   await visit(routes[0]);record("before",await gridState());
   await hit(".filter-tray-icon");await sleep(550);
   record("dialog",await popText());await button("Доп. условие");const caption=await js("[...document.querySelectorAll('.mud-menu-item')].find(e=>e.innerText.includes('IBAN')).innerText.trim()");
   await hit(".mud-menu-item",caption);
   await shot("condition");await button("Применить");await sleep(650);
   record("applied",await gridState());
   for(let i=1;i<=2;i++){
     const n=(await events()).filter(x=>x.kind!=="actor").length;
     await hit(".filter-chip--composite");await sleep(430);
     record("reopen"+i,await popText());await hit(".clay-filter-leaf button");
     await shot("removed"+i);await hit(".mud-dialog-actions button","Отмена");await sleep(520);
     record("cancel"+i,{delta:(await events()).filter(x=>x.kind!=="actor").length-n,...await gridState()});await shot("cancel"+i);
   }
   const n=(await events()).filter(x=>x.kind!=="actor").length;await find();
   record("again",{delta:(await events()).filter(x=>x.kind!=="actor").length-n,...await gridState()});
 },
 async settings(){
   await visit(routes[0]);
   for(const action of ["Отмена","Применить","Отмена"]){
     const n=(await events()).filter(x=>x.kind!=="actor").length;
     await hit(".toolbar-columns-btn");await sleep(570);
     const sw=await js("[...document.querySelectorAll('.column-settings-chip')].find(x=>x.querySelector('.clay-cs-cell--label').innerText.trim()==='Распорядитель').dataset.colIdx");
     record("manager-index",sw);
     const selector='.column-settings-chip[data-col-idx="'+sw+'"] .clay-cs-cell:nth-child(4) input';
     const checked=()=>js("document.querySelector("+JSON.stringify(selector)+").checked");
     const before=await checked();await hit(selector);const after=await checked();
     await shot("settings-"+action+before);await hit(".clay-column-settings-actions__main button",action);await sleep(450);
     record(action,{before,after,delta:(await events()).filter(x=>x.kind!=="actor").length-n,...await gridState()});
   }
   await find();await shot("manager-hidden");record("after",await gridState());
 },
 async paging(){
   await visit(routes[0]);record("focus",await traceKeys());record("initial",await gridState());
   record("pager",await js("[...document.querySelectorAll('.clay-grid-paginator button')].map(e=>e.title)"));
   const count=await js("document.querySelectorAll('.clay-grid-paginator button').length");
   await hit(".clay-grid-paginator button",null,count-2);record("next",await gridState());await shot("page2");
   for(const i of [1,2]){await hit("thead [data-col-sql=Name]");record("sort"+i,await gridState())}
   await shot("sorted");
   record("branch",await js("document.querySelector('thead [data-col-sql=Branch]').outerHTML.slice(0,1050)"));
   await hit("thead th:has([data-col-sql=Branch]) .clay-column-menu button");record("menu",await popText());await shot("group-menu");
   const item=await js("[...document.querySelectorAll('.mud-menu-item')].find(e=>e.getBoundingClientRect().width&&/группировать/i.test(e.innerText))?.innerText.trim()");
   if(!item)throw Error("group command unavailable");
   await hit(".mud-menu-item",item);await sleep(450);record("group",await gridState());await shot("grouped");
   record("groupDOM",await js("document.querySelector('tbody tr')?.innerText"));
   await hit("tbody tr button");await sleep(420);record("expanded",await gridState());await shot("expanded");
 },
 async actual(){
   for(const val of ['1','0','20260228']){
     await visit(["actual","/Search.aspx?StoreActual="+val+"&StoreExcept=91",search]);
     await shot("actual-"+val);record("date"+val,await gridState());await shot("date"+val);
   }
 },
 async delayed(){
   await go("/Search.aspx?StoreExcept=91",search);
   const n=(await events()).filter(x=>x.kind!=="actor").length;
   await replace(search,"slow");await enter();await sleep(250);
   record("held",{sql:(await events()).filter(x=>x.kind!=="actor").slice(n),focus:await focus()});
   try {await replace(search,"fast");await enter();await sleep(350);record("during",await gridState())}
   finally{await fetch(root+"/__release",{method:"POST"})}
   await sleep(650);record("released",await gridState());await shot("late-search");
   await hit(search);await enter();await sleep(400);record("following",await gridState());
 },
 async plan(){
   for(const via of ["key","button"]){
    await visit(routes[2]);record("planKeys",await traceKeys());
    const order=()=>js("[...document.querySelectorAll('tbody tr')].slice(0,5).map(r=>[r.querySelector('.store-plan-name')?.innerText,r.cells[1]?.innerText,r.querySelector('[role=checkbox]')?.ariaChecked])");
    async function insert(n){
     await replace('#store-target',n);if(via==="key")await enter();else await button("Вставить после");
     await sleep(300);
    }
    record(via+"-initial",await order());await insert("0");record(via+"-first",await order());
    await button("Исключить");await button("Отменить исключение");
    for(const i of [4,0,1])await hit("tbody tr [role=checkbox]",null,i);
    await insert("5");record(via+"-invalid",{order:await order(),warning:await text()});
    const number=(await order()).find(x=>x[0].endsWith("02"))[1];
    await insert(number);record(via+"-second",{number,order:await order(),warning:await text()});await shot("plan-"+via);
    await button("Отмена");await sleep(410);record("plan-cancel",await popText());
    await key("Escape",27);await sleep(380);record("plan-escape",{order:await order(),focus:await focus()});
   }
 },
 async card(){
   await visit(routes[1]);record("cardKeys",await traceKeys());
   await replace("#store-name","Изменено 42");await key("Tab",9);await button("Обновить");
   record("dirtyRefresh",await js("document.querySelector('#store-name').value"));
   await button("Отмена");await sleep(470);await shot("cancel-dialog");
   record("cancelDialog",await popText());await key("Escape",27);await sleep(450);
   record("escape",{focus:await focus(),dialog:await popText(),name:await js("document.querySelector('#store-name').value")});
   if(!await visible(".clay-editor-cancel-dialog"))await button("Отмена");await sleep(500);
   await hit(".clay-editor-cancel-dialog button","Отменить мои изменения и загрузить из БД");await sleep(430);
   record("reset",{name:await js("document.querySelector('#store-name').value"),focus:await focus()});
   await hit(".store-dates input");await replace(".store-dates input","31.02");await key("Tab",9);await sleep(240);await shot("partial");
   record("rawDate",await js("[...document.querySelectorAll('.store-dates input')].map(e=>e.value)"));
 },
 async types(){
   await visit(routes[5]);
   const required=()=>js("({marked:document.querySelectorAll('[data-clay-required-empty]').length,fields:[...document.querySelectorAll('#store-name,#store-iban')].map(e=>[e.id,e.value,e.disabled,e.getAttribute('aria-required'),getComputedStyle(e.closest('.mud-input')).backgroundColor]),summary:document.querySelector('.store-required-summary')?.innerText})");
   record("new",await required());await replace("#store-name","Проверка");await button("Применить");record("validation",await required());await shot("required");
   await go("/Store.aspx?id=0&_StoreType=2","#store-iban");record("pair",await required());
   await replace("#store-iban","IB");record("iban",await required());await replace("#store-iban","");record("clear",await required());
   await hit(".store-card [role=checkbox]",null,0);record("toggle",await required());await shot("unknown");
 },
 async lookups(){
   await visit(routes[1]);
   const fields=()=>js("[...document.querySelectorAll('.store-card .clay-field')].filter(e=>e.querySelector('.clay-select-button')).map(e=>[e.innerText.slice(0,50),e.querySelector('input')?.value])");
   record("fields",await fields());
   for(const title of ["Место хранения","Хранитель","Распорядитель","Ресурс","Тип склада"]){
     const idx=(await fields()).findIndex(x=>x[0].includes(title));if(idx<0)continue;
     const person=["Хранитель","Распорядитель"].includes(title);
     await hit(".store-card .clay-select-button",null,idx);await sleep(280);
     if(person){await send("Input.insertText",{text:"Се"});await sleep(580)}
     const list=()=>js("[...document.querySelectorAll('.clay-select-option')].map(x=>x.innerText.trim())");
     record(title,{list:await list(),focus:await focus(),targets:await targets()});
     await key("ArrowDown",40);await key("Escape",27);record(title+"-cancel",{list:await list(),focus:await focus()});
     await hit(".store-card .clay-select-button",null,idx);
     if(person){await send("Input.insertText",{text:"Се"});await sleep(580)}
     await key("ArrowDown",40);await enter();
     record(title+"-enter",{list:await list(),focus:await focus(),fields:await fields()});
   }
   await shot("lookups");
 }
 };
 const selected=mode.split("-");
 for(const name of selected)await attempt(name,actions[name]||(()=>more(name)));
}
async function targets(){return (await send("Target.getTargets",{},null)).targetInfos.filter(t=>t.type==="page"&&t.url.startsWith(root)).map(t=>new URL(t.url).pathname)}


async function attach(targetId){
 sessionId=(await send("Target.attachToTarget",{targetId,flatten:true},null)).sessionId;
 for(const api of ["Page","Network","Runtime"])await send(api+".enable");
 await size(1366,768);await sleep(300);
}
async function windowAt(part){
 for(let tries=0;tries<40;tries++){
  const t=(await send("Target.getTargets",{},null)).targetInfos.find(t=>t.type==="page"&&t.url.startsWith(root+part));
  if(t){await attach(t.targetId);return t.targetId}
  await sleep(100);
 }
 throw Error("missing window "+part);
}
async function closeChild(id,parent){
 await send("Target.closeTarget",{targetId:id},null);sessionId=parent;await sleep(450);
}
async function address(){
 return js("({path:location.pathname,query:[...new URL(location.href).searchParams].filter(([k])=>!['requestid','returnorigin','dt'].includes(k.toLowerCase())),name:window.name.replace(/[a-f0-9]{16,}/ig,'…')})")
}
async function more(name){
 const parent=sessionId;
 async function data(){
   return js("({value:document.querySelector('#store-name')?.value,title:document.title,count:document.querySelector('.clay-presence-count')?.innerText,alerts:[...document.querySelectorAll('.mud-alert')].map(e=>e.innerText),keys:Object.keys(sessionStorage).filter(k=>k.startsWith('clay-draft:')).map(k=>k.slice(0,40)),save:!![...document.querySelectorAll('button')].find(x=>x.innerText==='Применить'&&!x.disabled)})");
 }
 const actor=async v=>send("Network.setCookie",{name:"test-actor",value:v,url:root});
 const printName=async()=>hit("[role=menubar] button[title=Лицо]");
 if(name==="dossier"){
  for(const project of ["none","yes"]){
   await send("Network.setCookie",{name:"test-project",value:project,url:root});
   await go("/__menu","[role=menubar]");
   await printName();await sleep(360);
   record("project-"+project,await js("[...document.querySelectorAll('[role=menu] button')].map(e=>[e.innerText,e.disabled])"));await shot("project-"+project);
   if(project==="none")continue;
   await hit("[role=menu] button","Реквизиты");
   const child=await windowAt("/StorePerson.aspx");
   await wait("!!document.querySelector('.store-print-data')");
   record("dossier-open",{url:await address(),windows:await targets(),body:await text()});
   await hit("[data-print=isName] [role=checkbox]");await shot("requisites");await hit(".store-print");
   const report=await windowAt("/__report");
   record("report",{url:await address(),calls:(await events()).filter(x=>x.kind==="print-read").length});
   await closeChild(report,parent);await closeChild(child,parent);
  }
  return;
 }
 if(name==="open"){
  await go("/Search.aspx?clid=75&StoreExcept=91",search);await find();
  for(const [sel,path] of [['.store-person','/__party'],['.store-edit','/Store'],['.clay-grid-service-add','/Store']]){
   const before=(await events()).filter(x=>x.kind==="search").length;
   await hit(sel);const child=await windowAt(path);
   await sleep(600);record(sel,{address:await address(),focus:await focus(),text:await text()});
   if(sel===".store-edit"){
    await button("Отмена");await sleep(600);
    sessionId=parent;record("clean-close",await targets());
    if((await targets()).some(x=>x.endsWith("/Store")))await closeChild(child,parent);
   }else{
    if(sel===".clay-grid-service-add"){
     await replace("#store-name","Не сохранять");await button("Отмена");await sleep(420);
     record("dirty-cancel",await popText());await shot("unsaved-popup");
    }
    await closeChild(child,parent);
   }
   record("parent-"+sel,{focus:await focus(),searchDelta:(await events()).filter(x=>x.kind==="search").length-before,windows:await targets()});
  }
  return;
 }
 if(name==="create"){
   const n=(await events()).length;
   await go("/Search.aspx?clid=75&StoreSrchType=21&StoreSrchManager=7&StoreSrchKeeper=8&StoreSrchRsrc=4&StoreSrchStorage=3&StoreSrchName=Seed",search);
   await hit(".clay-grid-service-add");
   await windowAt("/Store");await wait("!!document.querySelector('#store-name')");
   record("new-child",await address());
   await replace("#store-name","Dock");await shot("new-dock");await button("OK");await sleep(1250);
   const open=await targets();if(open.length>1){record("child-after",await text());await shot("child-after")}
   sessionId=parent;
   record("created",{events:(await events()).slice(n).filter(x=>x.kind!=="actor"),windows:open,rows:await rows(),focus:await focus(),result:await js("document.querySelector('[data-store-id=\"42\"]')?.innerText")});
   await shot("parent-after");return;
 }
 if(name==="parties"){
   await visit(routes[2]);
   for(const cls of [".store-plan-keeper",".store-plan-manager"]){
     await hit(cls);const id=await windowAt("/__party");
     record(cls,await address());await closeChild(id,parent);
   }
   return;
 }
 if(name==="legacy"){
   for(const type of ["mvc","v4"]){
    await go("/Search.aspx?clid=75",search);
    const url=root+"/Search.aspx?return=1"+(type==="mvc"?"&mvc=1&control=field&multiReturn=1&callbackUrl="+encodeURIComponent(root+"/__callback"):"");
    await js("window.open("+JSON.stringify(url)+",'select_test')!==null");
    const id=await windowAt("/Search.aspx?return");
    await wait("!!document.querySelector('.clay-grid-search input')");await find();await hit(".store-pick");await sleep(700);
    sessionId=parent;
    record(type,{windows:await targets(),callback:(await events()).filter(x=>x.kind==="callback"),result:await js("Object.fromEntries(document.cookie.split('; ').filter(s=>/^(DlgRez|RetVal|ParentAction)=/.test(s)).map(s=>s.split('=')))")});
    if((await targets()).length>1)await closeChild(id,parent);
   }
   return;
 }
 if(name==="tabs"){
   await actor("54");await send("Network.setCookie",{name:"test-cut",value:"A",url:root});
   await visit(routes[1]);await sleep(520);
   await send("Network.deleteCookies",{name:"test-cut",url:root});
   const A=sessionId;
   await replace("#store-name","A54");await sleep(650);
   record("A",await data());await shot("A");
   await js("window.open(location.href,'duplicate')!==null");
   await sleep(800);const other=(await send("Target.getTargets",{},null)).targetInfos.find(x=>x.type==="page"&&x.openerId&&x.url.startsWith(root));
   if(!other)throw Error("A2 missing");
   await attach(other.targetId);
   await wait("!!document.querySelector('#store-name')");await sleep(400);
   const A2=sessionId;record("A2-initial",await data());await replace("#store-name","C54");await sleep(430);
   const ctx=await send("Target.createBrowserContext",{},null);
   const b=await send("Target.createTarget",{url:"about:blank",browserContextId:ctx.browserContextId},null);
   await attach(b.targetId);await actor("87");await visit(routes[1]);await sleep(600);
   const B=sessionId;record("B-initial",await data());await replace("#store-name","B87");await sleep(450);
   for(const [slot,s] of [["A",A],["A2",A2],["B",B]]){
    sessionId=s;record(slot+"-before",await data());await shot(slot+"-before");
   }
   sessionId=A;
   try{
    record("before-cut",(await events()).filter(x=>["up","down"].includes(x.kind)));
    await fetch(root+"/__cut",{method:"POST"});
    await sleep(1200);sessionId=B;await replace("#store-name","B87-live");await sleep(400);record("B-live",await data());
   }finally{
    sessionId=A;
   }
   await sleep(6500);record("A-after",await data());
   record("after-cut",(await events()).filter(x=>["up","down","test-disconnect"].includes(x.kind)));
   await replace("#store-name","A54-live");await sleep(600);record("A-following",await data());
   for(const [slot,s] of [["A",A],["A2",A2],["B",B]]){
    sessionId=s;await send("Page.reload",{ignoreCache:true});await sleep(1600);
    record(slot+"-reload",await data());await shot(slot+"-reload");
   }
   record("operators",(await events()).filter(x=>x.kind==="actor").map(x=>x.actor));return;
 }
 if(name==="route"){
   await go("/Store.aspx?id=42","#store-name");
   async function nav(id){await js("Blazor.navigateTo('Store.aspx?id="+id+"')");await sleep(680);return data()}
   for(const id of [43,42,45])record("route"+id,await nav(id));
   record("while-pending",await nav(43));await fetch(root+"/__release",{method:"POST"});await sleep(800);
   record("after-late",await data());record("return42",await nav(42));await replace("#store-name","A42-final");await sleep(500);
   record("next",await data());await shot("route42");return;
 }
 return additional(name);
}


async function additional(name){
 const delay=()=>sleep(900);
 const dialog=()=>js("[...document.querySelectorAll('.mud-dialog')].filter(e=>e.getBoundingClientRect().width>0).map(e=>[e.innerText.slice(0,200),[...e.querySelectorAll('button')].map(b=>[b.title,b.ariaLabel,b.innerText]),e.getBoundingClientRect().width])");
 const keyTab=()=>key("Tab",9);
 const fields=()=>js("[...document.querySelectorAll('.store-card .clay-field')].filter(e=>e.querySelector('.clay-select-button')).map(e=>[e.innerText.split('\\n')[0],e.querySelector('input')?.value])");
 const current=()=>js("({name:document.querySelector('#store-name')?.value,note:document.querySelector('#store-note')?.value,alerts:[...document.querySelectorAll('.mud-alert')].map(e=>e.innerText),date:[...document.querySelectorAll('.store-dates input')].map(e=>e.value)})");
 if(name==="keyboard"){
   await visit(routes[1]);await delay();record("first",await traceKeys());
   await replace("#store-name","Тест ОК");await enter();record("name-enter",await focus());
   await hit(".store-card textarea",null,(await js("document.querySelectorAll('.store-card textarea').length"))-1);
   await key("End",35);await enter();await send("Input.insertText",{text:"Новая строка"});await sleep(330);
   record("note-enter",await js("[...document.querySelectorAll('.store-card textarea')].map(x=>x.value)"));
   await button("Отмена");await delay();record("dialog",{state:await dialog(),focus:await focus()});await shot("cancel-before");
   await key("Escape",27);await delay();record("escape",{state:await dialog(),focus:await focus(),data:await current()});await shot("cancel-after-escape");
   if(!(await dialog()).length)await button("Отмена");await delay();
   const close=await js("[...document.querySelectorAll('.mud-dialog button')].findIndex(x=>!x.innerText.trim())");
   if(close>=0){await hit(".mud-dialog button",null,close);await delay();record("cross",{state:await dialog(),data:await current(),focus:await focus()})}
   if(!(await dialog()).length)await button("Отмена");await delay();
   await hit(".mud-dialog button","Продолжить редактирование");await delay();
   record("continue",{state:await dialog(),data:await current(),focus:await focus()});
   await button("Обновить");await delay();record("refresh",await current());
   await button("Отмена");await delay();await hit(".mud-dialog button","Отменить мои изменения и загрузить из БД");await delay();record("reset",await current());
   await replace(".store-dates input","31.02");await keyTab();await button("Обновить");await delay();record("incomplete",await current());await shot("unfinished");return;
 }
 if(name==="single"){
   await visit(routes[0]);await hit("thead th:has([data-col-sql=Name]) .clay-column-menu button");
   await hit(".mud-menu-item","Фильтровать");await delay();
   record("ordinary",{dialog:await dialog(),focus:await focus()});
   await replace(".clay-column-filter-dialog input:not([readonly]):not([type=hidden])","01");
   await shot("ordinary");await button("Применить");await delay();
   record("single-result",{grid:await gridState(),dialog:await dialog()});await shot("ordinary-result");
   return;
 }
 if(name==="dark"){
   for(const route of [routes[1],routes[2],routes[3]]){
    for(const theme of ["classic:light","classic:dark"]){
     await visit(route,theme,"comfortable");
     const check=await js("("+(()=>{
      const e=document.querySelector(".clay-checkbox-checkmark");if(!e)return null;
      const s=getComputedStyle(e),b=getComputedStyle(e.parentElement);
      return {color:s.borderBottomColor,background:b.backgroundColor,box:b.borderTopColor,checked:e.closest('[role=checkbox]').ariaChecked,width:s.width,height:s.height};
     }).toString()+")()");
     record(route[0]+theme,check);await shot("check-"+route[0]+theme.slice(8));
    }
   }return;
 }
 if(name==="narrow"){
   for(const route of routes.slice(0,4)){
    await size(360,800);await visit(route);await delay();
    const m=await inspect();record(route[0]+"-first",{rows:m.full,scroll:m.scroll,buttons:m.actions,focus:await focus()});
    const result=await js("("+(()=>{
      const e=document.querySelector(".store-plan-form .mud-table-container,.store-card-form .clay-entity-form-content,.store-search .mud-table-container,.store-print-form .clay-entity-form-content");
      const container=document.querySelector('.clay-entity-form-content');
      if(container)container.scrollTop=container.scrollHeight;
      if(e)e.scrollTop=e.scrollHeight;
      return [e?.scrollTop,container?.scrollTop];
    }).toString()+")()");await sleep(450);await shot("bottom-"+route[0]);record(route[0]+"-bottom",{result,full:(await inspect()).full});
    if(route[0]==="search"){
      await hit(".toolbar-columns-btn");await delay();record("columns-360",await dialog());await shot("columns-360");await key("Escape",27);await delay();record("esc-columns",await dialog())
    }
   }return;
 }
 if(name==="clids"){
   for(const [title,clid,query] of [["Место хранения",26,""],["Хранитель",15,"Се"],["Распорядитель",16,"Ве"],["Ресурс",17,""],["Тип склада",0,""]]){
    await visit(routes[1]);const list=()=>js("[...document.querySelectorAll('.clay-select-option')].map(x=>x.innerText.trim())");
    const idx=(await fields()).findIndex(x=>x[0].includes(title));
    async function show(){
     await hit(".store-card .clay-select-button",null,idx);
     if(query){await send("Input.insertText",{text:query});await sleep(300);await enter()}
     await sleep(600);
    }
    await show();record(title,{clid,options:await list(),targets:await targets(),focus:await focus()});await shot("select-"+clid);
    await key("ArrowDown",40);await key("Escape",27);
    record(title+"-cancel",{list:await list(),focus:await focus(),fields:await fields()});
    await show();await key("ArrowDown",40);record(title+"-arrow",await list());await enter();await sleep(470);
    record(title+"-enter",{list:await list(),focus:await focus(),fields:await fields(),windows:await targets()});
   }
   await shot("type-changed");return;
 }
 if(name==="printkeys"){
   await visit(routes[3]);record("tab",await traceKeys());
   await hit("button","English");await delay();record("en",await text());await shot("en");
   await hit("button","Очистить");await hit(".store-print");await delay();record("empty",await text());
   await hit("[data-print=isName] [role=checkbox]");await key("Space",32);record("space",await js("document.querySelector('[data-print=isName] [role=checkbox]').ariaChecked"));return;
 }
 if(name==="planfocus"){
   await visit(routes[2]);await delay();
   record("selected",{focus:await focus(),input:await js("document.querySelector('#store-target').outerHTML.slice(0,200)")});
   await hit("#store-target");await keyTab();record("tab",await focus());await button("В начало");await button("Отмена");await delay();
   record("dialog",await dialog());await key("Escape",27);await delay();record("after",{dialog:await dialog(),focus:await focus()});return;
 }
 if(name==="bankcheck"){
   for(const theme of ["classic:light","classic:dark"]){
    await go("/Store.aspx?id=0&_StoreType=2","#store-iban",theme);await delay();
    const state=()=>js("[...document.querySelectorAll('#store-name,#store-iban')].map(e=>[e.id,e.value,e.disabled,e.ariaRequired,getComputedStyle(e.closest('.mud-input')).backgroundColor])");
    record(theme+"-blank",await state());await shot("pair-"+theme.slice(8));
    await replace("#store-iban","IB");record(theme+"-iban",await state());await replace("#store-iban","");
    await replace("#store-name","N");record(theme+"-name",await state());await replace("#store-name","");
    await hit(".store-card [role=checkbox]");record(theme+"-unknown",await state());await shot("unknown-"+theme.slice(8));
   }return;
 }
 return extended(name);
}


async function extended(name){
 const parent=sessionId;
 async function modal(){
  return js("("+(()=>{
    const d=document.querySelector(".mud-dialog");
    if(!d)return null;
    const a=document.activeElement, r=d.getBoundingClientRect();
    return {width:r.width,height:r.height,inside:d.contains(a),active:a.tagName,activeName:a.id.slice(0,16),buttons:[...d.querySelectorAll("button")].map(b=>b.innerText.trim()||b.ariaLabel||b.title||"icon"),x:d.querySelector(".mud-button-close,.mud-dialog-close-button,.mud-ex-dialog-header-actions")?.outerHTML.slice(0,120),background:document.querySelector("#store-name")?.value}
  }).toString()+")()");
 }
 if(name==="modal"){
  await visit(routes[1]);await replace("#store-name","Правка");
  await hit("#store-note");await key("End",35);await enter();await send("Input.insertText",{text:"Примечание"});await sleep(550);
  record("textarea",await js("document.querySelector('#store-note').value"));
  await button("Отмена");await sleep(1500);record("shown",await modal());await shot("dialog-open");
  await key("Escape",27);await sleep(1400);record("esc",await modal());await shot("dialog-esc");
  if(await modal()){
    await send("Input.insertText",{text:"ФОН"});await sleep(340);
    record("behind",await js("document.querySelector('#store-note').value"));
    await key("Tab",9);record("tab",await modal());
    await hit(".mud-dialog button","Продолжить редактирование");await sleep(700);
  }
  await button("Отмена");await sleep(800);record("reopen",await modal());
  await key("Escape",27);await sleep(800);record("reopen-esc",await modal());return;
 }
 if(name==="cancel"){
  await go("/Search.aspx?clid=75&StoreExcept=91",search);await find();
  for(let i=0;i<2;i++){
   const start=(await events()).length;
   await hit(".clay-grid-service-add");const id=await windowAt("/Store");await wait("!!document.querySelector('#store-name')");
   await replace("#store-name","Отказ "+i);await button("Отмена");await sleep(700);
   record("cancel"+i,await modal());
   if(i===0)await hit(".mud-dialog button","Закрыть без сохранения");else await send("Target.closeTarget",{targetId:id},null);
   await sleep(1100);sessionId=parent;
   record("after"+i,{targets:await targets(),focus:await focus(),calls:(await events()).slice(start).filter(x=>["search","synthetic-save"].includes(x.kind))});
  }return;
 }
 if(name==="hint"){
  for(const w of [360,460,461,1155]){
   await size(w,800);await visit(routes[0]);await sleep(400);
   const v=await js("(()=>{const e=document.querySelector('.filter-tray-hint'),r=e.getBoundingClientRect();return {x:r.x+6,y:r.y+5,title:e.closest('[title]')?.title||null,text:e.innerText,clip:[e.clientWidth,e.scrollWidth]}})()");
   await send("Input.dispatchMouseEvent",{type:"mouseMoved",x:v.x,y:v.y});await sleep(1200);
   record("hint"+w,{...v,tooltips:await js("[...document.querySelectorAll('[role=tooltip],.mud-tooltip')].filter(e=>e.getBoundingClientRect().width>0).map(e=>e.innerText)")});await shot("hint"+w);
  }return;
 }
 if(name==="ack"){
   await go("/Search.aspx?clid=75",search);
   await js("window.calls=[];window.receiver={invokeMethodAsync:async (m,id,r,v)=>{window.calls.push({method:m,revision:r,value:v});return 'Accepted'}};true");
   const token="12345678901234567890123456789012";
   await js("claySelectAdvancedSearch.open("+JSON.stringify(root+"/Search.aspx?returnFormat=items&clid=75")+","+JSON.stringify(token)+",receiver,false,true);true");
   const id=await windowAt("/Search.aspx?returnFormat");
   await wait("!!document.querySelector('.clay-grid-search input')");await find();
   record("child",await address());
   await js("window.answers=[];window.addEventListener('message',e=>{if(e.data?.type==='clay-select-ack')window.answers.push(e.data.decision)});true");
   const post=async value=>{await js("window.opener.postMessage("+JSON.stringify({type:"clay-select-return",requestId:token,revision:1,receipt:"a".repeat(32),value:[{value,label:"Склад № "+value}]})+",location.origin);true");await sleep(300)};
   await post(71);await post(71);await post(72);
   record("acks",await js("window.answers"));await closeChild(id,parent);
   record("receiver",await js("window.calls"));return;
 }
 if(name==="focusplan"){
   await visit(routes[2]);await sleep(1000);
   record("plan", {focus:await focus(),available:await js("document.querySelector('#store-target').matches(':enabled')")});
   await send("Input.insertText",{text:"2"});await sleep(200);record("typed",await js("document.querySelector('#store-target').value"));await shot("no-focus");
   await hit("#store-target");await send("Input.insertText",{text:"2"});record("manual",await js("document.querySelector('#store-target').value"));
   await button("Отмена");await sleep(1000);record("modal",await modal());await key("Escape",27);await sleep(1000);record("modal-esc",await modal());await shot("plan-escape");return;
 }
 if(name==="raw"){
   await visit(routes[1]);await replace(".store-dates input","31.02");await sleep(500);
   const show=()=>js("[document.querySelector('.store-dates input').value,document.querySelector('.store-card').innerText.slice(0,210)]");
   record("before",await show());await key("Tab",9);record("blur",await show());await shot("raw-before");
   await button("Обновить");await sleep(2100);record("after",await show());await shot("raw-after");return;
 }
 if(name==="valid"){
   for(const x of ['20260229','1','0','20240229']){
     await go("/Search.aspx?StoreActual="+x+"&StoreExcept=91",".store-search");
     if(await visible(search))await find();
     record(x,{grid:await gridState(),body:await text()});
   }return;
 }
 return verifyLast(name);
}


async function verifyLast(name){
 const parent=sessionId;
 async function logDialog(label){
  const res=await js("("+(()=>{
    const d=document.querySelector(".mud-dialog"),f=document.activeElement;
    if(!d)return {open:false,focus:f.tagName};
    const title=d.querySelector(".mud-dialog-title");
    return {open:true,focus:f.tagName,id:f.id.slice(0,20),inside:d.contains(f),value:f.value,
      title:title?.innerText,closeIcons:title?.querySelectorAll('button,[role=button],svg,[title]').length,
      actions:[...d.querySelectorAll("button")].map(b=>b.innerText.trim()||b.ariaLabel||b.title||"icon"),
      header:title&&[title.offsetWidth,title.offsetHeight],width:d.offsetWidth,scroll:d.scrollWidth}
  }).toString()+")()");
  record(label,res);await shot(label);
 }
 if(name==="modalproof"){
   await visit(routes[1]);
   await replace("#store-name","ABC");
   await button("Отмена");await sleep(2100);await logDialog("modal-shown");
   await key("Escape",27);await sleep(1500);await logDialog("modal-after");
   for(const type of ["keyDown","keyUp"])await send("Input.dispatchKeyEvent",{type,key:"x",code:"KeyX",windowsVirtualKeyCode:88,...(type==="keyDown"?{text:"x"}:{})});
   await sleep(350);await logDialog("modal-background");
   if(await visible(".clay-editor-cancel-dialog"))await hit(".mud-dialog button","Продолжить редактирование");
   await sleep(800);record("continued",await js("document.querySelector('#store-name').value"));
   await button("Отмена");await sleep(1400);await logDialog("modal-reopened");
   await key("Escape",27);await sleep(950);record("dialogAfter",await visible(".clay-editor-cancel-dialog"));return;
 }
 if(name==="dialog360"){
   await size(360,800);await visit(routes[0]);await hit(".toolbar-columns-btn");await sleep(1350);await logDialog("settings-360");
   await key("Escape",27);await sleep(1450);await logDialog("settings-esc");
   if(await visible(".mud-dialog"))await button("Отмена");
   await sleep(800);await hit(".filter-tray-icon");await sleep(1350);await logDialog("custom-360");
   await key("Escape",27);await sleep(1100);await logDialog("custom-esc");return;
 }
 if(name==="d5"){
   for(const a of ["","1","0","20261227"]){
    await visit(["actual","/Search.aspx?StoreExcept=91"+(a?"&StoreActual="+a:""),search]);
    const set=await rows();
    if(set.length===50){
     const n=await js("document.querySelectorAll('.clay-grid-paginator button').length");
     await hit(".clay-grid-paginator button",null,n-2);await sleep(320);
     set.push(...await rows());
    }
    record("set"+a,set);
   }
   return;
 }
 if(name==="alias"){
   for(const [label,route,ready] of routes.slice(0,4)){
    const short=route.replace(".aspx","");
    await go(short,ready);await sleep(380);
    record(label,await js("({base:document.baseURI,path:location.pathname,css:!!document.querySelector('link[href*=stores-search]')?.sheet,js:typeof storesWindow,blazor:typeof Blazor,caption:document.title})"));
   }return;
 }
 if(name==="returnfocus"){
   await go("/Search.aspx?clid=75&StoreSrchType=21&StoreSrchManager=7&StoreSrchKeeper=8&StoreSrchRsrc=4&StoreSrchStorage=3&StoreSrchName=Seed",search);
   const count=(await events()).length;
   await wait("!!document.querySelector('.clay-grid-service-add')");await hit(".clay-grid-service-add");await windowAt("/Store");await wait("!!document.querySelector('#store-name')");
   record("address",await address());
   await replace("#store-name","Dock");await button("OK");await sleep(2400);sessionId=parent;
   record("return",{targets:await targets(),focus:await focus(),n:(await events()).slice(count).filter(x=>["search","synthetic-save"].includes(x.kind)),row:await js("document.querySelector('[data-store-id=\"42\"]')?.innerText")});
   await shot("returned");return;
 }
 if(name==="direct"){
   await go("/Search.aspx?StoreManager=7&StoreExcept=91&clid=75",search);
   const id=await js("window.open(location.origin+new URL(document.baseURI).pathname+'Search.aspx?return=1&clid=75&StoreExcept=91','realV4')!==null");
   if(!id)throw Error("popup blocked");
   await windowAt("/Search.aspx?return=1");
   await wait("!!document.querySelector('.clay-grid-search input')");await find();
   await hit(".clay-grid-paginator button",null,(await js("document.querySelectorAll('.clay-grid-paginator button').length"))-2);
   await wait("!!document.querySelector('[data-store-id=\"71\"]')");
   const index=await js("[...document.querySelectorAll('[data-store-id]')].findIndex(x=>x.dataset.storeId==='71')");
   await hit(".store-pick",null,index);await sleep(850);sessionId=parent;
   record("legacy71",{windows:await targets(),ret:await js("document.cookie.split('; ').find(s=>s.startsWith('RetVal='))")});return;
 }
 if(name==="pause"){
   await go("/Store.aspx?id=42","#store-name");
   await sleep(600);await replace("#store-name","Код 42");await key("Tab",9);await sleep(750);
   await button("Отмена");await sleep(1800);await logDialog("cancel-lost");
   await key("Escape",27);await sleep(1000);await logDialog("cancel-lost-esc");return;
 }
 if(name==="widths"){
   for(const kind of ["columns","filter","cancel"]){
    await size(1920,1080);await visit(kind==="cancel"?routes[1]:routes[0]);
    if(kind==="cancel"){await replace("#store-name","ABC");await button("Отмена")}
    else await hit(kind==="filter"?".filter-tray-icon":".toolbar-columns-btn");
    await sleep(1350);
    for(const w of [1920,1366,1155,651,601,600,461,460,360]){
      await size(w,w===1920?1080:w===1366?768:800);await sleep(250);
      const m=await js("("+(()=>{
       const d=document.querySelector(".mud-dialog");
       if(!d)return null;
       const box=el=>{const r=el.getBoundingClientRect();return [Math.round(r.left),Math.round(r.right),Math.round(r.width),Math.round(r.y),Math.round(r.bottom)]};
       return {viewport:[innerWidth,innerHeight],dialog:box(d),buttons:[...d.querySelectorAll("button")].filter(e=>e.getBoundingClientRect().width>0).map(e=>[e.innerText.trim()||e.ariaLabel||e.title||"icon",...box(e)]),
         scroll:[d,d.parentElement,document.documentElement].map(x=>[x.clientWidth,x.scrollWidth,getComputedStyle(x).overflowX]),
         focus:d.contains(document.activeElement),label:d.querySelector(".mud-dialog-title")?.innerText};
      }).toString()+")()");
      record(kind+w,m);await shot(kind+w);
    }
    if(kind==="columns"){
      const point=await js("(()=>{const e=[...document.querySelectorAll('.clay-cs-cell--label')].find(x=>x.innerText.includes('Подразделение'));const r=e.getBoundingClientRect();return {x:r.x+10,y:r.y+10}})()");
      await send("Input.dispatchMouseEvent",{type:"mouseMoved",...point});await sleep(1350);
      record("labelHint",await js("[...document.querySelectorAll('[role=tooltip],.mud-tooltip')].filter(e=>e.getBoundingClientRect().width>0).map(e=>e.innerText)"));
      await shot("labelHint");
    }
    await size(1920,1080);
    if(await visible(".mud-dialog"))await hit(".mud-dialog button",kind==="cancel"?"Продолжить редактирование":"Отмена");
    await sleep(540);
   }
   return;
 }
 if(name==="fresh"){
    for(const w of [360,460,461,1155,1366,1920]){
      for(const type of ["filter","cancel","columns"]){
       await size(w,w===1920?1080:w===1366?768:800);
       await visit(type==="cancel"?routes[1]:routes[0]);
       if(type==="cancel"){await replace("#store-name","ABC");await button("Отмена")}
       else await hit(type==="filter"?".filter-tray-icon":".toolbar-columns-btn");
       await sleep(1100);
       const metric=await js("("+(()=>{
         const d=document.querySelector(".mud-dialog");
         const r=d.getBoundingClientRect();
         const box=e=>{const b=e.getBoundingClientRect();return [Math.round(b.left),Math.round(b.top),Math.round(b.right),Math.round(b.bottom)]};
         return {rect:box(d),width:innerWidth,height:innerHeight,focus:d.contains(document.activeElement),actions:[...d.querySelectorAll("button")].filter(x=>x.offsetWidth>0).map(e=>[e.innerText.trim()||"icon",...box(e)]),
          scroll:[d,d.parentElement,document.documentElement].map(x=>[x.clientWidth,x.scrollWidth,getComputedStyle(x).overflowX])};
       }).toString()+")()");
       record("fresh-"+type+w,metric);await shot("fresh-"+type+w);
      }
    }return;
 }
 if(name==="v4"){
   for(const [i,w,h] of [[1,1147,863],[4,1167,899],[0,2058,345],[2,1607,239]]){
    await size(w,h);await visit(routes[i]);await sleep(550);
    record(routes[i][0],await inspect());await shot("ref-"+routes[i][0]);
   }
   await size(1920,1080);await go("/Store.aspx?id=0","#store-name");await sleep(450);
   record("empty",await inspect());await shot("empty");
   return;
 }
 if(name==="race"){
   for(const ms of [0,80,900]){
     await go("/Store.aspx?id=42","#store-name");
     await replace(".store-dates input","31.02");await sleep(330);
     const read=()=>js("[document.querySelector('.store-dates input').value,document.querySelector('.store-dates input').getAttribute('aria-invalid'),document.querySelector('.store-dates .mud-input-error')!==null]");
     const entered=await read();
     for(const type of ["keyDown","keyUp"])await send("Input.dispatchKeyEvent",{type,key:"Tab",code:"Tab",windowsVirtualKeyCode:9});await sleep(ms);const blur=await read();await shot("input"+ms);
     await button("Обновить");await sleep(1250);
     record("raw"+ms,{entered,blur,after:await read(),message:await js("document.querySelector('.mud-snackbar-content-message')?.innerText")});
     await shot("refresh"+ms);
   }
   return;
 }
 if(name==="tooltip"){
   await size(360,800);await visit(routes[0]);await hit(".toolbar-columns-btn");await sleep(900);
   const item=await js("(()=>{const e=[...document.querySelectorAll('.clay-cs-cell--label')].find(x=>x.innerText.includes('Подразделение')).firstElementChild;const r=e.getBoundingClientRect();return {x:r.x+8,y:r.y+6,title:e.closest('[title]')?.title||null,text:e.innerText,clip:[e.clientWidth,e.scrollWidth]}})()");
   await send("Input.dispatchMouseEvent",{type:"mouseMoved",x:item.x,y:item.y});await sleep(1800);
   record("department",{...item,tooltips:await js("[...document.querySelectorAll('[role=tooltip],.mud-tooltip')].filter(e=>e.getBoundingClientRect().width>0).map(e=>e.innerText)")});await shot("department");return;
 }
 if(name==="picker"){
   for(const [idx,query] of [[2,"Ве"],[3,"Се"]]){
    const state=()=>js("({values:[...document.querySelectorAll('.store-card .clay-select-input')].map(e=>e.value),list:[...document.querySelectorAll('.clay-select-option')].map(e=>e.innerText),canApply:![...document.querySelectorAll('button')].find(e=>e.innerText==='Применить')?.disabled,heading:document.title})");
    for(const how of ["type","list"]){
     await visit(routes[1]);await sleep(550);
     record(how+idx+"-initial",await state());
     if(how==="list")await hit(".store-card .clay-select-button",null,idx);
     else await hit(".store-card .clay-select-input",null,idx);
     if(how==="type"){
       await send("Input.dispatchKeyEvent",{type:"keyDown",key:"a",code:"KeyA",modifiers:2,windowsVirtualKeyCode:65});
       await send("Input.dispatchKeyEvent",{type:"keyUp",key:"a",code:"KeyA",modifiers:2,windowsVirtualKeyCode:65});
       await send("Input.insertText",{text:query});await sleep(280);
     }
     record(how+idx+"-pending",await state());
     await key("Escape",27);await sleep(1000);record(how+idx+"-esc",await state());await shot(how+idx+"-esc");
     await key("Tab",9);await sleep(600);record(how+idx+"-tab",await state());
    }
   }return;
 }
 throw Error("unknown mode");
}
