// Только локальная сборка prepare.py. Ожидания — ТипыДокументов и форма Vacation.
const {firefox}=require('playwright-core')
const assert=require('node:assert/strict')
const host='http://localhost:'+Number(process.env.SZ_TEST_PORT||15573)
const names=[
 'Служебная записка на рублёвую оплату',
 'Служебная записка на рублевую оплату нерезиденту',
 'Служебная записка на валютную оплату',
 'Служебная записка на оплату налогов',
 'Служебная записка на оплату налогов с ФОТ'
]
;(async()=>{
 const b=await firefox.launch({headless:true})
 try{
  const c=await b.newContext({locale:'ru-RU',viewport:{width:1920,height:1080}})
  await c.route('**/*',r=>new URL(r.request().url()).origin===host?r.continue():r.abort())
  const p=await c.newPage()
  p.setDefaultTimeout(5000)
  const state=async form=>{
   const response=await c.request.post(host+'/_sz/state?form='+form,{headers:{'X-SZ':'fixture'}})
   assert.ok(response.ok())
   return response.json()
  }
  const header=p.locator('h1.clay-document-title')
  const actions=p.locator('.clay-document-actions a')
  const commands=['выполнено-работа завершена','подписать']
  const problems=[]
  const ready=async url=>{
   await p.goto(host+url)
   await p.locator('[data-document-ready=yes]').waitFor()
   await p.waitForTimeout(200)
  }
  for(const [i,name] of names.entries()){
   const path='/sz'+(i+1)+'.aspx'
   await ready(path+'?id=0')
   const current=await header.innerText()
   const actual=await actions.allTextContents()
   const tab=await p.title()
   const expected=name+' (Новый документ)'
   const errors=await p.locator('.clay-document-heading [data-denial]').allTextContents()
   console.log(path,JSON.stringify({current,tab,actual,errors}))
   if(current!==expected || tab!==expected || JSON.stringify(commands)!==JSON.stringify(actual) || errors.length){
    problems.push(path);continue
   }
   assert.equal(await header.getAttribute('title'),expected)
   const start=await state(i+1)
   for(const command of commands){
    await ready(path+'?id=0')
    const feedback=p.locator('.clay-document-scroll .mud-alert:visible')
    assert.equal(await feedback.count(),0)
    await p.getByRole('link',{name:command,exact:true}).click()
    await feedback.waitFor()
    assert.match(await feedback.innerText(),/Обязательное поле/)
    await p.waitForFunction(()=>document.activeElement?.closest('[data-clay-field]')?.dataset.clayField!=null)
    assert.equal(await p.evaluate(()=>document.activeElement.closest('[data-clay-field]').dataset.clayField),['Плательщик','Due','Валюта суммы','Due','Due'][i])
    assert.equal(await p.locator('.clay-document-heading [data-denial]').count(),0)
    assert.deepEqual(await actions.allTextContents(),commands)
    assert.equal(await p.locator('.mud-dialog:visible').count(),0)
   }
   const end=await state(i+1)
   for(const key of ['documentRequests','signatureRequests','numberCalls','coreWrites','signWrites'])
    assert.equal(end[key],start[key],key)
   await ready(path+'?id=31')
   const persisted=name+' №Т-31 от 01.01.2026'
   assert.equal(await header.innerText(),persisted)
   assert.equal(await p.title(),persisted)
   assert.deepEqual(await actions.allTextContents(),commands)
   await p.goto(host+path+'?id=31&prn=yes')
   assert.equal(await header.innerText(),persisted)
   assert.equal(await p.title(),persisted)
   assert.equal(await actions.count(),0)
   await ready(path+'?id=31&noSign=1')
   assert.equal(await actions.count(),0)
   await ready(path+'?id=35')
   assert.equal(await p.locator('[data-document-command=Sign],[data-document-command=Finish]').count(),0)
   console.log('PASS',path)
  }
  assert.deepEqual(problems,[])
 }finally{await b.close()}
})().catch(err=>{console.error(err);process.exitCode=1})
