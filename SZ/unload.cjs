// Только тестовая форма с синтетическим документом. Реальные события браузера и штатный транспорт.
const {firefox}=require('playwright-core')
const assert=require('node:assert/strict')
const host='http://localhost:'+Number(process.env.SZ_TEST_PORT||15573)
;(async()=>{
 const b=await firefox.launch({headless:true})
 const ctx=await b.newContext({locale:'ru-RU',viewport:{width:1440,height:940}})
 await ctx.route('**/*',r=>new URL(r.request().url()).origin===host?r.continue():r.abort())
 const p=await ctx.newPage()
 const error=[]
 p.on('pageerror',e=>error.push(e.message))
 let stay=true,prompts=0
 p.on('dialog',async dialog=>{
   assert.equal(dialog.type(),'beforeunload')
   prompts++
   if(stay)await dialog.dismiss()
   else await dialog.accept()
 })
 p.setDefaultTimeout(7500)
 const ready=async()=>{
   await p.locator('[data-document-ready=yes]').waitFor()
   await p.waitForTimeout(300)
 }
 const edit=p.locator('.sz-fields textarea:visible').first()
 const button=name=>p.getByRole('button',{name,exact:true}).first()
 const count=async()=>await (await ctx.request.post(host+'/_sz/state',{headers:{'X-SZ':'fixture'}})).json()
 try{
   await p.goto(host+'/sz1.aspx?id=31')
   await ready()
   await edit.fill('Оставить в редакторе')
   await button('Обновить').hover()
   await p.waitForTimeout(500)
   await p.evaluate(()=>{setTimeout(()=>location.reload(),0)})
   for(let n=0;!prompts && n<50;n++)await p.waitForTimeout(60)
   assert.equal(prompts,1)
   await p.waitForTimeout(160)
   assert.equal(await edit.inputValue(),'Оставить в редакторе')
   await p.mouse.move(3,3)
   await button('Применить').hover()
   const hint=p.getByText('Сохранить без закрытия',{exact:true}).first()
   await hint.waitFor()
   await p.mouse.move(3,3)
   await hint.waitFor({state:'hidden'})
   await button('Обновить').click()
   assert.equal(await edit.inputValue(),'Оставить в редакторе')
   assert.equal((await count()).documentRequests,0)
   console.log('PASS отказ от ухода, повторное наведение и доступная команда')
   stay=false
   for(let i=0;i<8;i++){
     await edit.fill('Временное изменение '+i)
     await button(i%2?'Отмена':'Обновить').hover()
     await p.waitForTimeout(365)
     await p.reload()
     await ready()
     assert.equal(await edit.inputValue(),'Проверка')
     assert.equal((await count()).documentRequests,0)
     assert.equal(prompts,2+i)
   }
   console.log('Подтверждённых уходов',prompts-1,'ошибок JS',error.length)
   assert.deepEqual(error,[])
 }finally{await b.close()}
})().catch(err=>{console.error(err);process.exitCode=1})
