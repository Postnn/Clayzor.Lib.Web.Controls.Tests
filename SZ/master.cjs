// Только изолированное приложение prepare.py.
const {firefox}=require('playwright-core')
const assert=require('node:assert/strict')
const host='http://localhost:'+Number(process.env.SZ_TEST_PORT||15573)
;(async()=>{
 const b=await firefox.launch({headless:true})
 const ctx=await b.newContext({locale:'ru-RU',viewport:{width:1440,height:850}})
 await ctx.route('**/*',r=>new URL(r.request().url()).origin===host?r.continue():r.abort())
 const p=await ctx.newPage()
 p.setDefaultTimeout(5200)
 const group=p.getByRole('group',{name:'Справка и оформление'})
 const button=name=>p.getByRole('button',{name,exact:true}).first()
 const check=async(step)=>{
  await p.locator('[data-step="'+step+'"]').waitFor()
  assert.equal(await group.count(),1)
  assert.equal(await group.locator('button,a').count(),3)
  assert.equal(await p.locator('h1.clay-page-title').count(),1)
  assert.equal(await p.title(),await p.locator('h1.clay-page-title').innerText())
  assert.equal(await p.locator('.mud-typography-h6,.mud-typography-h5:not(.clay-page-title)').count(),0)
 }
 const choose=async(key,label)=>{
  await p.locator('[data-clay-field="'+key+'"] button').last().click()
  await p.locator('[role=listbox]:visible').getByRole('option',{name:label,exact:true}).first().click()
  await p.waitForTimeout(140)
 }
 try{
  await p.goto(host+'/')
  await check(0)
  for(const density of ['comfortable','compact','extra-compact']){
   await button('Плотность интерфейса').click()
   await p.locator('[data-clay-density-option="'+density+'"]').click()
   await p.waitForTimeout(270)
   const size=await p.locator('h1.clay-page-title').evaluate(h=>getComputedStyle(h).fontSize)
   console.log('master',density,size)
   assert.ok(parseFloat(size)<=14)
   for(const width of [1440,390,320]){
    await p.setViewportSize({width,height:790})
    const bar=await group.boundingBox()
    assert.ok(bar.x+bar.width<=width && bar.x+bar.width>width-36 && bar.y<45)
    assert.ok(await p.evaluate(()=>document.documentElement.scrollWidth<=innerWidth))
   }
   await p.setViewportSize({width:1440,height:850})
  }
  await button('Тема оформления').click()
  await p.locator('[data-clay-theme-option="classic:dark"]').click()
  await button('Справка').click()
  await p.locator('.mud-snackbar').filter({hasText:'Справка не настроена'}).waitFor()
  await p.goto(host+'/master.aspx')
  await check(0)
  await choose('Плательщик','Альфа')
  await button('Далее').click()
  await check(1)
  await p.getByText('Коммерческий платёж',{exact:true}).click()
  for(const [step,key,label] of [[2,'Получатель','Бета'],[3,'Валюта платежа','RUB'],[4,'Банк','Банк']]){
    await button('Далее').click()
    await check(step)
    await choose(key,label)
  }
  await button('Далее').click()
  await check(5)
  await button('Далее').click()
  await check(6)
  await button('Создать').click()
  await p.locator('[data-document-ready=yes]').waitFor()
  assert.equal(await group.count(),1)
  assert.equal(await p.locator('.clay-page-bar').count(),0)
  console.log('PASS master, all steps, editor')
  for(const path of ['/autosz.ashx','/sz1.aspx?fieldID=74']){
   await p.goto(host+path)
   await p.locator('.mud-alert').first().waitFor()
   assert.equal(await group.count(),1)
   assert.equal(await p.locator('h1.clay-page-title').count(),1)
  }
  console.log('PASS invalid entry')
 }catch(e){console.log((await p.locator('body').innerText()).slice(0,300));throw e}
 finally{await b.close()}
})().catch(err=>{console.error(err);process.exitCode=1})
