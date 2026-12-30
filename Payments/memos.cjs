// Только локальная пара приложений, уже подготовленные синтетические документы.
// Порядок PY176_MEMOS: четыре завершённых СЗ1–4, две СЗ5 с одной Summa1,
// затем незавершённые СЗ3 и СЗ4. Сценарий не вызывает сохранение или подпись.
const {firefox}=require('playwright-core'),assert=require('node:assert/strict')
const origin='http://localhost:5032',sz='http://localhost:5030'
;(async()=>{
 const b=await firefox.launch({headless:true,firefoxUserPrefs:{
  'network.negotiate-auth.trusted-uris':origin+','+sz,'network.automatic-ntlm-auth.trusted-uris':origin+','+sz,
  'network.negotiate-auth.delegation-uris':'','network.proxy.type':0,'dom.disable_open_during_load':false,
  'network.websocket.enabled':false,'signon.rememberSignons':false
 }})
 try{
 const c=await b.newContext({locale:'ru-RU',viewport:{width:1366,height:900}})
 await c.routeWebSocket('**/*',ws=>ws.close())
 await c.route('**/*',r=>[origin,sz].includes(new URL(r.request().url()).origin)?r.continue():r.abort())
 const ids=(process.env.PY176_MEMOS||'').split(',').map(Number)
 assert.ok(ids.length===8 && ids.every(x=>Number.isSafeInteger(x)&&x>0))
 const p=await c.newPage()
 p.setDefaultTimeout(7500)
 p.on('pageerror',e=>console.log('error',e.message.slice(0,120)))
 p.on('response',r=>{if(r.status()>=400 && r.status()!=401)console.log(r.status(),new URL(r.url()).pathname)})
p.setDefaultTimeout(13000)
for(const [n,id,part] of [[1,ids[0]],[2,ids[1]],[3,ids[2]],[4,ids[3]],[5,ids[4],0],[5,ids[5],7]]){
 await p.goto(sz+'/sz'+n+'.aspx?Id='+id)
 const btn=p.getByRole('button',{name:n==5?/Поручение ·/:n==3?'Создать SWIFT':'Создать поручение'})
 await btn.first().waitFor()
 if(n==5)assert.equal(await btn.count(),1)
 // Список может ещё пересчитывать ширину при первых событиях показа окна.
 await p.waitForFunction(()=>[...document.querySelectorAll('tbody')].every(x=>x.clientWidth>0))
 await p.waitForTimeout(600)
 const before=await p.locator('tbody').allInnerTexts()
 const [q,req]=await Promise.all([p.waitForEvent('popup'),c.waitForEvent('request',{predicate:r=>r.url().startsWith(origin+'/f')&&r.isNavigationRequest()}),btn.first().click()])
 const url=new URL(req.url())
 assert.equal(url.searchParams.get('docid'),String(id));assert.equal(url.searchParams.get('fieldId'),null)
 if(n==5)assert.equal(url.searchParams.get('part'),String(part))
 assert.equal(url.pathname,n==3?'/f2259.aspx':'/f2066.aspx')
 await q.locator('[data-document-ready=yes] .payment').waitFor({timeout:11500})
 assert.equal(await q.locator('.bases summary').innerText(),'Основания · 1')
 if(n==5)assert.equal(await q.locator('[data-clay-field=Kbk] input').first().inputValue(),'99900000000000000'+String(part+1).padStart(3,'0'))
 await q.getByRole('button',{name:'Отмена',exact:true}).first().click()
 const dlg=q.locator('.mud-dialog:visible').last();await dlg.waitFor({timeout:6000})
 const cancel=dlg.getByRole('button',{name:/Закрыть без сохранения|Не сохранять|Отменить.*закрыть/i}).first()
 await Promise.all([q.waitForEvent('close',{timeout:5000}),cancel.click()])
 await p.bringToFront()
 await p.waitForFunction(expected=>{
   const actual=[...document.querySelectorAll('tbody')].map(x=>x.innerText)
   return JSON.stringify(expected)===JSON.stringify(actual)
 },before,{timeout:5000})
 assert.deepEqual(before,await p.locator('tbody').allInnerTexts())
 console.log('cancelled',n,part??'',url.pathname)
}
for(const [n,id] of [[3,ids[6]],[4,ids[7]]]){
 await p.goto(sz+'/sz'+n+'.aspx?Id='+id)
 await p.locator('[data-document-ready=yes]').waitFor()
 await p.waitForTimeout(1000)
 assert.equal(await p.getByRole('button',{name:/Создать (SWIFT|поручение)/}).count(),0)
 const r=await p.goto(sz+'/sz'+n+'.aspx?prn=yes&Id='+id)
 assert.equal(r.status(),200)
 assert.equal(await p.locator('img.barcode').count(),1)
 assert.equal(await p.getByRole('button').count(),0)
 console.log('open and print',n)
}
 }finally{await b.close()}
})().catch(err=>{console.error(err.message.slice(0,320));process.exitCode=1})
