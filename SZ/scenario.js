// Только локальная сборка prepare.py, все изменения в памяти тестового процесса.
const {firefox}=require('playwright-core')
const assert=require('node:assert/strict')
const host='http://localhost:'+Number(process.env.SZ_TEST_PORT||15573)
module.exports = function scenario(run){
;(async()=>{
 const b=await firefox.launch({headless:true})
 const ctx=await b.newContext({locale:'ru-RU',viewport:{width:1440,height:940}})
 await ctx.route('**/*',r=>new URL(r.request().url()).origin===host?r.continue():r.abort())
 const p=await ctx.newPage()
 const errors=[]
 await p.addInitScript(()=>{
   addEventListener('pagehide',()=>console.debug('sz-test:pagehide'),{once:true})
   addEventListener('pageshow',()=>console.debug('sz-test:pageshow'),{once:true})
 })
 let leaving=false
 p.on('console',message=>{
   if(message.text()==='sz-test:pagehide')leaving=true
   if(message.text()==='sz-test:pageshow')leaving=false
 })
 p.on('pageerror',error=>{
   console.log('Ошибка JS',leaving?'после pagehide':'активный экран',error.name,error.message,error.stack?.slice(0,400))
   errors.push(error.message.slice(0,200))
 })
 p.setDefaultTimeout(5800)
 p.on('dialog',async dialog=>{
   if(dialog.type()!=='beforeunload'){
     errors.push('Неожиданный диалог '+dialog.type())
     await dialog.dismiss()
     return
   }
   // Отдельно воспроизводим мгновенный ответ драйвера через SZ_UNLOAD_MS=0.
   const ms=Number(process.env.SZ_UNLOAD_MS??500)
   if(ms)await new Promise(resolve=>setTimeout(resolve,ms))
   await dialog.accept()
 })
 const field=k=>p.locator('[data-clay-field="'+k+'"] input:visible').first()
 const purpose=p.locator('.sz-fields textarea:visible').first()
 const button=name=>p.getByRole('button',{name,exact:true}).first()
 const choose=async(key,label)=>{
  const box=p.locator('[data-clay-field="'+key+'"]')
  if(await field(key).inputValue())await field(key).fill(label)
  await box.locator('button').last().click()
  await p.locator('[role=listbox]:visible').getByRole('option',{name:label,exact:true}).first().click()
  await p.waitForTimeout(300)
 }
 const ready=async()=>{
  await p.locator('[data-document-ready=yes]').waitFor()
  await p.waitForTimeout(250)
 }
 // Между независимыми опытами сначала явно отменяем тестовый ввод штатной командой.
 // F5, смена цели во время запроса и возврат на том же владельце выполняются отдельно.
 const go=async url=>{
   if(p.url()==='about:blank')return p.goto(url)
   const dirty=button('Применить')
   if(!process.env.SZ_LEAVE_DIRTY && await dirty.count() && await dirty.isEnabled() &&
       await p.locator('[data-document-ready=yes]').count()){
     await button('Отмена').click()
     const dlg=p.locator('.mud-dialog:visible').last()
     await dlg.getByRole('button',{name:/Вернуть исходные значения|Отменить мои изменения и загрузить из БД/}).click()
     await dlg.waitFor({state:'hidden'})
     await p.waitForFunction(()=>Array.from(document.querySelectorAll('button')).some(x=>x.textContent.trim()==='Применить'&&x.disabled))
     await ready()
   }
   await Promise.all([p.waitForNavigation({waitUntil:'domcontentloaded'}),p.evaluate(target=>location.assign(target),url)])
 }
 const reload=()=>Promise.all([p.waitForNavigation({waitUntil:'domcontentloaded'}),p.evaluate(()=>location.reload())])
 const open=async(i,id)=>{await go(host+'/sz'+i+'.aspx?id='+id);await ready()}
 const edit=async(input,value)=>{await input.fill(value);await input.press('Tab');await p.waitForTimeout(270)}
 const decision=async(yes,expected)=>{
  const dialog=p.locator('.mud-dialog:visible').last()
  await dialog.locator('.clay-confirm-message').waitFor()
  assert.match(await dialog.innerText(),expected)
  await dialog.getByRole('button',{name:yes?'Да':'Отмена',exact:true}).click()
  await dialog.waitFor({state:'hidden'})
  await p.waitForTimeout(230)
 }
 const invoke=async name=>{
   const response=await ctx.request.post(host+'/_sz/'+name,{headers:{'X-SZ':'fixture'}})
   assert.ok(response.ok())
   return response.json()
 }
 const stat=form=>invoke('state?form='+form)
 const number=async key=>Number((await field(key).inputValue()).replace(/\s/g,'').replace(',','.'))
 try{
  await run({assert,b,ctx,p,host,field,purpose,button,choose,ready,open,edit,decision,stat,number,invoke,go,reload})
  assert.deepEqual(errors,[])
 }catch(e){console.log(p.url(),(await p.locator('body').innerText()).slice(-920));throw e}
 finally{await b.close()}
})().catch(err=>{console.error(err);process.exitCode=1})
}
