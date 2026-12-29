// Только локальная сборка prepare.py, все изменения в памяти тестового процесса.
const {firefox}=require('playwright-core')
const assert=require('node:assert/strict')
const host='http://localhost:'+Number(process.env.SZ_TEST_PORT||15573)
;(async()=>{
 const b=await firefox.launch({headless:true})
 const ctx=await b.newContext({locale:'ru-RU',viewport:{width:1440,height:940}})
 await ctx.route('**/*',r=>new URL(r.request().url()).origin===host?r.continue():r.abort())
 const p=await ctx.newPage()
 p.setDefaultTimeout(5800)
 p.on('dialog',d=>d.type()==='beforeunload'?d.accept():d.dismiss())
 const field=k=>p.locator('[data-clay-field="'+k+'"] input:visible').first()
 const purpose=p.locator('.sz-fields textarea:visible').first()
 const button=name=>p.getByRole('button',{name,exact:true}).first()
 const choose=async(key,label)=>{
  const box=p.locator('[data-clay-field="'+key+'"]')
  await box.locator('button').last().click()
  await p.locator('[role=listbox]:visible').getByRole('option',{name:label,exact:true}).first().click()
  await p.waitForTimeout(300)
 }
 const ready=async()=>{
  await p.locator('[data-document-ready=yes]').waitFor()
  await p.waitForTimeout(250)
 }
 const open=async(i,id)=>{await p.goto(host+'/sz'+i+'.aspx?id='+id);await ready()}
 const edit=async(input,value)=>{await input.fill(value);await input.press('Tab');await p.waitForTimeout(270)}
 const decision=async(yes,expected)=>{
  const dialog=p.locator('.mud-dialog:visible').last()
  await dialog.locator('.clay-confirm-message').waitFor()
  assert.match(await dialog.innerText(),expected)
  await dialog.getByRole('button',{name:yes?'Да':'Отмена',exact:true}).click()
  await dialog.waitFor({state:'hidden'})
  await p.waitForTimeout(230)
 }
 const stat=async form=>(await ctx.request.post(host+'/_sz/state?form='+form,{headers:{'X-SZ':'fixture'}})).json()
 const number=async key=>Number((await field(key).inputValue()).replace(/\s/g,'').replace(',','.'))
 try{
  const change=async key=>{
   const response=await ctx.request.post(host+'/_sz/'+key,{headers:{'X-SZ':'fixture'}})
   assert.ok(response.ok())
  }
  await change('withdraw')
  await change('unknown')
  await open(1,31)
  const scripts=await p.evaluate(()=>[...document.scripts].map(x=>x.src).filter(x=>/draftStore/i.test(x)))
  assert.deepEqual(scripts,[])
  const before=await stat(1)
  await p.getByRole('link',{name:'подписать',exact:true}).click()
  await p.waitForTimeout(600)
  await button('Обновить').click()
  await p.waitForTimeout(600)
  const after=await stat(1)
  assert.equal(after.signatureRequests-before.signatureRequests,1)
  assert.equal(after.signWrites-before.signWrites,1)
  assert.ok(await button('Применить').isDisabled())
  const disabled=p.getByRole('link',{name:'подписать',exact:true})
  assert.equal(await disabled.getAttribute('aria-disabled'),'true')
  assert.equal(await disabled.getAttribute('tabindex'),'-1')
  await disabled.dispatchEvent('click')
  await p.waitForTimeout(350)
  assert.equal((await stat(1)).signatureRequests-before.signatureRequests,1)
  await p.reload()
  await ready()
  assert.equal(await p.locator('.clay-document-history li').count(),1)
  assert.equal((await stat(1)).signatureRequests-before.signatureRequests,1)
  console.log('PASS нет подключения хранилища черновиков, одна попытка подписи, одно подтверждение независимо после F5')
 }catch(e){console.log(p.url(),(await p.locator('body').innerText()).slice(-920));throw e}
 finally{await b.close()}
})().catch(err=>{console.error(err);process.exitCode=1})
