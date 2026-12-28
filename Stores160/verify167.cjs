// Запуск через browser04.cjs <каталог хоста> verify167 <набор>. Только изолированная оснастка #165.
const assert=require("node:assert/strict");
module.exports=async function(api) {
 const {record,js,send,shot,size,go,hit,button,focus,wait,sleep,replace,enter,key,events,visit,routes,targets,
   windowAt,closeChild,rows,search,visible,root,attach,parent,select}=api;
 const test=process.argv[4],failed=[];
 const pause=()=>sleep(480);
 const active=()=>js("({id:document.activeElement.id,tag:document.activeElement.tagName,inside:!!document.activeElement.closest('.mud-dialog'),focused:document.hasFocus(),trigger:!!document.activeElement.closest('.clay-grid-service-add,.store-edit,.clay-grid-search'),label:document.activeElement.innerText?.trim().slice(0,40)})");
 const calls=async()=> (await events()).filter(x=>["card","search","synthetic-save","preference"].includes(x.kind));
 const show=()=>wait("!!document.querySelector('.mud-dialog')");
 const gone=()=>wait("!document.querySelector('.mud-dialog')");
 const action=label=>hit(".mud-dialog-actions button",label);
 async function tab(reverse=false){
   for(const type of ["keyDown","keyUp"]) await send("Input.dispatchKeyEvent",{type,key:"Tab",code:"Tab",windowsVirtualKeyCode:9,modifiers:reverse?8:0});
   await sleep(70);
 }
 async function typed(k) {
   for(const type of ["keyDown","keyUp"])await send("Input.dispatchKeyEvent",{type,key:k,code:/\d/.test(k)?"Digit"+k:"Key"+k.toUpperCase(),windowsVirtualKeyCode:k.toUpperCase().charCodeAt(0),...(type==="keyDown"?{text:k}:{})});
   await sleep(180);
 }
 async function scenario(label,run){
  try{await run();record(label,"PASS")}
  catch(e){failed.push(label);record(label,{error:e.message.slice(0,420),active:await active()});await shot(label+"-fail").catch(()=>{})}
 }
 async function cycle(){
  const seen=[];
  for(const back of [false,true])for(let i=0;i<6;i++){
   await tab(back);
   const a=await active();assert(a.inside,"Tab left dialog");seen.push(a.label);
  }
  return seen;
 }
 const current=selector=>js("document.querySelector("+JSON.stringify(selector)+")?.value");
 const dirty=()=>js("!![...document.querySelectorAll('.clay-form-toolbar-button')].find(x=>x.innerText.trim()==='Применить'&&!x.disabled)");
 async function cancelCheck(plan){
    await visit(routes[plan?2:1]);
    const field=plan?"#store-target":"#store-name";
    const original=await current(field);
    await replace(field,"ABC");
    if(plan)await button("В начало");
    await hit(field);
    const before=(await calls()).length;
    for(const how of ["esc","cross","continue"]){
      await button("Отмена");await show();await pause();
      const a=await active();assert(a.inside,"background focus");
      assert(await visible(".mud-dialog-title .mud-button-close"),"missing close button");
      await typed("x");
      assert.equal(await current(field),"ABC");
      const sequence=await cycle();
      for(const caption of ["Продолжить редактирование","Закрыть без сохранения","Отменить мои изменения и загрузить из БД",""])
        assert(sequence.includes(caption),"Tab skipped "+caption);
      await shot((plan?"plan":"card")+"-"+how);
      if(how==="esc")await key("Escape",27);
      else if(how==="cross")await hit(".mud-dialog-title .mud-button-close");
      else await action("Продолжить редактирование");
      await gone();await pause();
      const after=await active();
      record((plan?"plan":"card")+how,{a,sequence,after,delta:(await calls()).length-before});
      assert.equal(after.id,field.slice(1));assert.equal(await current(field),"ABC");assert.equal((await calls()).length,before);
    }
    await button("Отмена");await show();await pause();await action("Отменить мои изменения и загрузить из БД");await gone();await pause();
    if(plan)assert.notEqual(await current(field),"ABC");
    else {assert.equal((await calls()).length,before+1);assert.equal(await current(field),original)}
 }
 if(test==="modal"){
   for(const plan of [false,true])await scenario("023-030-"+(plan?"plan":"card"),()=>cancelCheck(plan));
   await scenario("023-settings",async()=>{
    await visit(routes[0]);await hit(".toolbar-columns-btn");await show();await pause();
    assert((await active()).inside);const old=await current(search);await typed("x");
    assert.equal(await current(search),old);
    await cycle();await action("Отмена");await gone();
   });
 }
 if(test==="dates"){
  for(const w of [1920,360])for(const i of [0,1])for(const ms of [0,80,900]){
   const label="024-"+w+"-"+i+"-"+ms;
   await scenario(label,async()=>{
    await size(w,w===1920?1080:800);await visit(routes[1]);await pause();
    const selector=".store-dates .clay-field:nth-child("+(i+1)+") input:not([type=hidden])";
    const original=await current(selector);assert(original);
    const count=(await calls()).length;
    await replace(selector,"31.02");
    for(const type of ["keyDown","keyUp"])await send("Input.dispatchKeyEvent",{type,key:"Tab",code:"Tab",windowsVirtualKeyCode:9});
    await sleep(ms);await button("Обновить");await pause();
    const visibleValue=await current(selector);
    const message=await js("document.body.innerText.includes('Уведомления обновлены')");
    const delta=(await calls()).length-count;
    record(label+"-state",{original,visibleValue,delta,message});
    if(ms===0)await shot(label);
    assert.equal(visibleValue,"31.02");assert.equal(delta,0);assert(message);
    if(ms===900){
      await button("Отмена");await show();await pause();await action("Отменить мои изменения и загрузить из БД");await gone();await pause();
      assert.equal(await current(selector),original);assert.equal((await calls()).length,count+1);
      await send("Page.reload",{ignoreCache:true});await sleep(950);
      await wait("!!document.querySelector("+JSON.stringify(selector)+")");
      assert.equal(await current(selector),original);
    }
    if(ms===80){
      await replace(selector,original);await tab();await pause();await button("Обновить");await pause();
      assert.equal(await current(selector),original);assert.equal((await calls()).length,count+1);
    }
   });
  }
  await scenario("024-clean",async()=>{
   await visit(routes[1]);await pause();const before=(await calls()).length;await button("Обновить");await pause();
   assert.equal((await calls()).length,before+1);
  });
 }
 if(test==="picker"){
   const values=()=>js("[...document.querySelectorAll('.store-card .clay-select-input')].map(e=>e.value)");
   async function input(i,text) {
     await hit(".store-card .clay-select-input",null,i);
     for(const type of ["keyDown","keyUp"])await send("Input.dispatchKeyEvent",{type,key:"a",code:"KeyA",modifiers:2,windowsVirtualKeyCode:65});
     if(text)await send("Input.insertText",{text});else await key("Backspace",8);
     await sleep(240);
   }
   for(const i of [2,3])await scenario("025-"+i,async()=>{
    await visit(routes[1]);await pause();const initial=await values();record("original"+i,initial);
    assert.equal(initial[4],"Логистика");assert.equal(initial[6],"Договор поставки");
    for(const how of ["list","type","edited"]){
      if(how==="edited")await replace("#store-name","ABC");
      if(how==="list")await hit(".store-card .clay-select-button",null,i);
      else await input(i,i===2?"Ве":"Се");
      await key("Escape",27);await tab();await pause();
      record("cancel"+i+how,{values:await values(),dirty:await dirty()});
      assert.deepEqual(await values(),initial);assert.equal(await dirty(),how==="edited");
      if(how==="edited")assert.equal(await current("#store-name"),"ABC");
      if(how==="type"){
        const n=(await calls()).length;
        await button("Обновить");await pause();
        assert.equal((await calls()).length,n+1,"cancelled selection was considered changed");
        assert.deepEqual(await values(),initial);
      }
    }
    await shot("picker"+i);
    await input(i,"");await tab();await pause();const cleared=await values();
    record("cleared"+i,cleared);assert.equal(cleared[i],"");assert(!cleared.includes("Договор поставки"));if(i===3)assert(!cleared.includes("Логистика"));
    await button("Отмена");await show();await pause();await action("Отменить мои изменения и загрузить из БД");await gone();await pause();
    assert.deepEqual(await values(),initial);
    await send("Page.reload",{ignoreCache:true});await sleep(1150);
    assert.deepEqual(await values(),initial);assert(!await dirty());
   });
   await scenario("025-replace",async()=>{
     await visit(routes[1]);await hit(".store-card .clay-select-button",null,3);await pause();
     await hit(".clay-select-option","Север");await pause();const v=await values();record("replacement",v);
     assert.equal(v[3],"Север");assert(!v[4]&&!v[6]);assert(await dirty());
     await button("Отмена");await show();await pause();await action("Отменить мои изменения и загрузить из БД");await gone();await pause();
   });
   await scenario("025-late",async()=>{
     await visit(routes[1]);const original=await values();
     const before=(await events()).filter(x=>x.kind==="delayed-lookup").length;
     await input(2,"Late");await enter();
     try{
       assert((await events()).filter(x=>x.kind==="delayed-lookup").length>before);
       await key("Escape",27);await tab();
     }finally{await fetch(root+"/__release",{method:"POST"})}
     await pause();assert.deepEqual(await values(),original);assert(!await dirty());
     await replace("#store-name","ABC");assert(await dirty());
   });
 }


 async function fit(label) {
   await sleep(350);
   const report=await js("("+(()=>{
      const d=document.querySelector(".mud-dialog"),rect=e=>{const r=e.getBoundingClientRect();return [r.left,r.top,r.right,r.bottom].map(Math.round)};
      return {viewport:[innerWidth,innerHeight],dialog:rect(d),title:rect(d.querySelector(".mud-dialog-title")),
       scroll:[...d.querySelectorAll(".mud-dialog-content,.clay-column-settings-list,.clay-filter-dialog-content")].map(e=>[e.clientHeight,e.scrollHeight,e.clientWidth,e.scrollWidth]),
       actions:[...d.querySelectorAll(".mud-dialog-actions button,.clay-filter-group__header button")].filter(e=>e.offsetWidth).map(e=>[e.innerText.trim(),...rect(e)]),
       inside:d.contains(document.activeElement)};
   }).toString()+")()");
   record(label,report);
   const [w,h]=report.viewport;
   const check=([l,t,r,b])=>l>=-1&&t>=-1&&r<=w+1&&b<=h+1&&r>l&&b>t;
   assert(check(report.dialog)&&check(report.title),"dialog outside viewport");
   for(const [text,...box] of report.actions)assert(check(box),text+" outside viewport");
   assert(report.actions.length>=3);
   assert(report.dialog[2]-report.dialog[0]>=Math.min(w-32,540),"unexpectedly narrow dialog");
   assert(report.inside,"focus lost");
   return report;
 }
 async function drag(){
    const pt=await js("(()=>{const r=document.querySelector('.mud-dialog-title').getBoundingClientRect();return {x:r.x+85,y:r.y+22}})()");
    await send("Input.dispatchMouseEvent",{type:"mouseMoved",...pt});
    await send("Input.dispatchMouseEvent",{type:"mousePressed",...pt,button:"left",clickCount:1});
    for(let i=1;i<=5;i++){
      await send("Input.dispatchMouseEvent",{type:"mouseMoved",x:pt.x+45*i,y:pt.y+12*i,buttons:1,button:"left"});await sleep(42);
    }
    await send("Input.dispatchMouseEvent",{type:"mouseReleased",x:pt.x+225,y:pt.y+60,button:"left",clickCount:1});
 }
 if(test==="sizes"){
  for(const kind of ["columns","filter","cancel"])await scenario("027-"+kind,async()=>{
    await size(1920,1080);await visit(routes[kind==="cancel"?1:0]);
    if(kind==="cancel"){await replace("#store-name","ABC");await button("Отмена")}
    else await hit(kind==="filter"?".filter-tray-icon":".toolbar-columns-btn");
    await show();await pause();
    await fit(kind+"-initial");
    for(const [w,h] of [[1366,768],[360,800],[1920,1080]]){
       await size(w,h);await fit(kind+"-plain"+w);await tab();assert((await active()).inside);
    }
    const before=await fit(kind+"-restored");
    await drag();const moved=await fit(kind+"-moved");
    assert.notEqual(before.dialog[0],moved.dialog[0],"drag did not move dialog");
    for(const [w,h] of [[1366,768],[360,800],[1920,1080]]){
       await size(w,h);await fit(kind+w);await shot(kind+w);
       await tab();assert((await active()).inside);await tab(true);assert((await active()).inside);
    }
    await size(360,800);await pause();
    await action(kind==="cancel"?"Продолжить редактирование":"Отмена");await gone();
    if(kind==="cancel")assert.equal(await current("#store-name"),"ABC");
  });
 }
 if(test==="filter"){
   for(const w of [360,460,461,1155,1366,1920])await scenario("026-"+w,async()=>{
    await size(w,w===1920?1080:w===1366?768:800);await visit(routes[0]);
    await hit(".filter-tray-icon");await show();await pause();await fit("filter"+w);
    await hit(".clay-filter-group__header button","ИЛИ");await hit(".clay-filter-group__header button","И");
    await button("Доп. условие");await hit(".mud-menu-item","С IBAN");await shot("filter"+w);
    await action("Применить");await gone();await pause();
    const expected=Array.from({length:47},(_,i)=>(i+1)*2);
    assert.deepEqual(await rows(),expected);
    for(let pass=0;pass<2;pass++){
      const n=(await calls()).length;
      await hit(".filter-chip--composite");await show();await pause();
      assert(await js("document.querySelector('.clay-filter-leaf').innerText.includes('С IBAN')"));
      await hit(".clay-filter-leaf button");
      assert(!await visible(".clay-filter-leaf"));
      if(pass===0)await action("Отмена");
      else{
       let count=0;while((await active()).label!=="Отмена"&&count++<15)await tab();
       assert.equal((await active()).label,"Отмена");await enter();
      }
      await gone();await pause();assert.deepEqual(await rows(),expected);assert.equal((await calls()).length,n);
    }
    const before=(await calls()).length;
    await hit(search);await enter();await pause();const last=(await calls()).slice(before);
    assert.equal(last.length,1);assert.equal(last[0].excluded,91);assert(last[0].iban);
    assert.deepEqual(await rows(),expected);record("repeat"+w,last);
   });
 }
 if(test==="plan"){
   await scenario("029",async()=>{
    await visit(routes[2]);
    for(let i=0;i<2;i++){
      if(i){await send("Page.reload",{ignoreCache:true});await sleep(950)}
      await wait("document.activeElement?.id==='store-target'");await typed("2");
      assert.equal(await current("#store-target"),"2");await shot("first-digit"+i);
      await tab();const next=await active();assert.equal(next.label,"Вставить после");
      await pause();assert.equal((await active()).label,next.label);
      await replace("#store-target","");
    }
   });
 }
 if(test==="contrast"){
   for(const theme of ["classic:dark","classic:light"])for(const route of [routes[1],routes[2],routes[3]])await scenario("028-"+theme+route[0],async()=>{
    await visit(route,theme);
    const colors=await js("("+(()=>{
      return [...document.querySelectorAll('[role=checkbox]')].slice(0,10).map(e=>{
        const box=e.querySelector('.clay-checkbox-box'),mark=e.querySelector('.clay-checkbox-checkmark,.clay-checkbox-indeterminate');
        return {state:e.ariaChecked,disabled:e.ariaDisabled,bg:getComputedStyle(box).backgroundColor,border:getComputedStyle(box).borderTopColor,
          mark:mark?(e.ariaChecked==='mixed'?getComputedStyle(mark).backgroundColor:getComputedStyle(mark).borderBottomColor):null};
      })
    }).toString()+")()");
    const light=rgb=>rgb.match(/\d+/g).slice(0,3).reduce((a,c,i)=>a+[.2126,.7152,.0722][i]*(c/255<=.04045?c/3294.6:((c/255+.055)/1.055)**2.4),0);
    const ratio=(a,b)=>(Math.max(a,b)+.05)/(Math.min(a,b)+.05);
    for(const c of colors){
      c.ratio=ratio(light(c.bg),light(c.mark||c.border));
      if(c.disabled!=="true")assert(c.ratio>=3,JSON.stringify(c));
    }
    assert(colors.some(c=>c.state==="true")&&colors.some(c=>c.state==="false"));
    record(route[0]+theme,colors);await shot(route[0]+theme.slice(8));
   });
 }


 if(test==="return"){
   for(const how of ["cancel","refused","close","pencil","other","ok"])await scenario("031-"+how,async()=>{
     const add=".clay-grid-service-add",pencil=how==="pencil",trigger=pencil?".store-edit":add;
     await go("/Search.aspx?clid=75&StoreSrchType=21&StoreSrchManager=7&StoreSrchKeeper=8&StoreSrchRsrc=4&StoreSrchStorage=3&StoreSrchName=Seed",search);
     if(pencil)await api.find();
     await wait("!!document.querySelector("+JSON.stringify(trigger)+")");
     const n=(await calls()).length;
     await hit(trigger);
     const id=await windowAt("/Store");await wait("!!document.querySelector('#store-name')");
     const childSession=await js("location.pathname");
     select(parent);const before=await active();
     const children=await send("Target.getTargets",{},null);
     const current=children.targetInfos.find(x=>x.targetId===id);
     assert(current?.openerId);
     await attach(id);
     const other=how==="other"?await send("Target.createTarget",{url:"about:blank"},null):null;
     if(how==="close"||other)await closeChild(id,parent);
     else {
       if(!pencil)await replace("#store-name",how==="refused"?"":"Dock");
       if(how==="refused"){
         await button("OK");await wait("!!document.querySelector('.store-required-summary')");
         assert.equal((await targets()).length,2);
         await shot("validation-refusal");
       }
       if(how==="ok")await button("OK");
       else{
          await button("Отмена");
          if(!pencil){await show();await pause();await action("Закрыть без сохранения")}
       }
       select(parent);
     }
     await sleep(1450);
     const left=await targets();assert.equal(left.length,1,"child still open");
     if(other){
       assert.equal(await js("document.hasFocus()"),false);
       await send("Target.closeTarget",{targetId:other.targetId},null);await pause();
     }
     const after=await active(), delta=(await calls()).slice(n);
     record(how,{before,childSession,left,after,delta});
     assert(before.trigger);assert(after.focused&&after.trigger);
     if(after.tag==="BUTTON")assert(await js(pencil?"document.activeElement.dataset.storeEditId==='1'":"document.activeElement.classList.contains('clay-grid-service-add')"));
     assert.equal(delta.filter(x=>x.kind==="synthetic-save").length,how==="ok"?1:0);
     assert.equal(delta.filter(x=>x.kind==="search").length,how==="ok"?1:0);
     if(how==="ok")assert.equal(await js("document.querySelector('[data-store-id=\"42\"]').innerText"),"Dock");
     await shot("return-"+how);
     if(after.tag==="BUTTON"){
       await enter();const next=await windowAt("/Store");
       assert.equal((await targets()).length,2);
       assert.equal(await js("new URL(location.href).searchParams.get('id')"),pencil?"1":"0");
       await closeChild(next,parent);
     }else{
       await typed("z");assert((await current(search)).includes("z"));
     }
   });
 }


 if(test==="states"){
   for(const theme of ["classic:dark","classic:light"])await scenario("028-states-"+theme,async()=>{
     await visit(routes[0],theme);
     await hit(".toolbar-select-btn");await hit("tbody [role=checkbox]");
     const sample=async s=>js("("+((s)=>{
       const el=document.querySelector(s),box=el.querySelector(".clay-checkbox-box"),state=el.ariaChecked;
       const indicator=el.querySelector(".clay-checkbox-indeterminate,.clay-checkbox-checkmark");
       return {state,disabled:el.ariaDisabled,opacity:getComputedStyle(el).opacity,background:getComputedStyle(box).backgroundColor,border:getComputedStyle(box).borderTopColor,
         mark:indicator?(state==="mixed"?getComputedStyle(indicator).backgroundColor:getComputedStyle(indicator).borderBottomColor):null};
     }).toString()+")("+JSON.stringify(s)+")");
     const mixed=await sample("thead [role=checkbox]");record("mixed"+theme,mixed);
     assert.equal(mixed.state,"mixed");assert.notEqual(mixed.background,mixed.mark);
     await shot("mixed-"+theme.slice(8));
     await go("/StorePerson.aspx?personId=99","[role=checkbox]",theme);
     const disabled=".store-print-data [data-account] .clay-checkbox--disabled";
     await wait("!!document.querySelector("+JSON.stringify(disabled)+")");
     const before=await sample(disabled);record("disabled"+theme,before);
     await hit(disabled);assert.deepEqual(await sample(disabled),before);await shot("disabled-"+theme.slice(8));
   });
 }
 if(test==="insets"){
   for(const density of ["comfortable","compact","extra-compact"])await scenario("inset-"+density,async()=>{
     await visit(routes[4],"classic:light",density);
     const values=await js("("+(()=>{
      const sample=e=>{
       const style=getComputedStyle(e), root=e.closest(".mud-input,.clay-select-field");
       return e.getBoundingClientRect().x-root.getBoundingClientRect().x+parseFloat(style.paddingLeft)+parseFloat(style.borderLeftWidth);
      };
      return [...document.querySelectorAll(".clay-select-input,#store-name,#store-iban,#store-branch,#store-note")].map(sample);
     }).toString()+")()");
     assert(values.length>=8);record("insets"+density,values);
     assert(values.every(x=>x===(density==="extra-compact"?7:14)));
     await shot("insets-"+density);
   });
 }


 if(test==="keys"){
   for(const w of [360,460,461])await scenario("026-keys-"+w, async()=>{
     await size(w,800);await visit(routes[0]);await hit(".filter-tray-icon");await show();await pause();
     async function to(caption){
       for(let i=0;i<20;i++){
        const a=await active();assert(a.inside,"tab escaped");
        if(a.label===caption)return;
        await tab();
       }
       throw Error("not reachable: "+caption);
     }
     await to("ИЛИ");await enter();await to("И");await enter();
     await to("Доп. условие");await enter();await wait("!!document.querySelector('.mud-menu-item')");
     await hit(".mud-menu-item","С IBAN");await pause();await to("Применить");await enter();await gone();await pause();
     assert.equal((await rows()).length,47);
     await hit(".filter-chip--composite");await show();await pause();
     await to("Отмена");await enter();await gone();
     record("keyResult"+w,await rows());
   });
 }

 if(failed.length)throw Error(failed.join(","));
};
