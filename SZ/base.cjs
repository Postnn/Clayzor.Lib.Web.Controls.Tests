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
  const base=host+'/memos/'
  for(const locale of ['ru-RU','en-US']){
    const lang=await b.newContext({locale})
    await lang.route('**/*',r=>new URL(r.request().url()).origin===host?r.continue():r.abort())
    const q=await lang.newPage()
    q.setDefaultTimeout(5800)
    for(const n of [4,5]){
      await q.goto(base+'sz'+n+'.aspx?id=31')
      await q.locator('[data-document-ready=yes]').waitFor()
      const help=q.locator('.sz-period details')
      await help.locator('summary').click()
      assert.match(await help.innerText(),locale==='en-US'?/Month.01.2026/:/МС.01.2026/)
      const period=q.locator('[data-clay-field=Period] input').first()
      for(const [text,expected] of [['Year.00.2025','ГД.00.2025'],['Quarter.04.2025','КВ.04.2025'],['Month.12.2025','МС.12.2025'],['Decade.36.2025','ДК.36.2025']]){
        if(n===4){
          await edit(period,locale==='en-US'?text:expected)
          assert.equal(await period.inputValue(),expected)
        }
      }
      if(n===4){
        for(const text of ['КВ.05.2025','ДК.37.2025']){
          await edit(period,text)
          await q.getByText('Период вне допустимого диапазона.').waitFor()
          assert.equal(await period.inputValue(),text)
        }
      }
    }
    await lang.close()
    console.log('PASS справка двух налоговых форм и границы периода',locale)
  }
  const failures=[]
  p.on('response',r=>{if(r.status()>=400 && !r.url().endsWith('favicon.ico'))failures.push([r.status(),new URL(r.url()).pathname])})
  await p.goto(base+'master.aspx')
  await p.locator('.sz-master input').first().waitFor()
  await choose('Плательщик','Альфа')
  await button('Далее').click()
  await p.locator('.sz-master[data-step="1"]').waitFor()
  await p.reload()
  await p.locator('.sz-master input').first().waitFor()
  for(const i of [1,2,3,4,5]){
   const page=base+'sz'+i+'.aspx?id=31'
   await p.goto(page)
   await ready()
   assert.equal(await p.locator('base').getAttribute('href'),'/memos/')
   await p.reload()
   await ready()
   const calendar=p.locator('[data-clay-field=Due] .mud-input-adornment-icon-button')
   await calendar.click()
   await p.locator('.mud-picker-calendar:visible').first().waitFor()
   await p.keyboard.press('Escape')
   for(const msg of [true,false]){
     await p.goto(page+'&prn=yes'+(msg?'&msg=yes':''))
     assert.equal(await p.locator('script,input,button').count(),0)
     assert.equal(await p.locator('.barcode').count(),1)
     assert.ok(await p.locator('.barcode').evaluate(x=>x.naturalHeight>0))
     assert.equal(await p.locator('.messages').count(),msg?1:0)
     const body=await p.locator('body').innerText()
     assert.match(body,/120/)
     assert.match(body,/Бета/)
     if(i===2){assert.match(body,/0002/);assert.match(body,/0003/)}
     if(i===3)assert.match(body,/Валюта платежа · USD/)
     if(i<3)assert.match(body,/20 ?%/)
     if(i<4)assert.match(body,/Итого 120/)
   }
   assert.equal((await stat(i)).documentRequests,0)
   console.log('PASS /memos, F5, печать, переписка включена и выключена',i)
  }
  // Стандартный зонд hot reload в Development не является ресурсом приложения.
  const hot=failures.filter(([code,path])=>code===404 && path==='/_framework/dotnet-browser-tools/hot-reload-settings.json')
  console.log('Development hot reload 404',hot.length)
  assert.deepEqual(failures.filter(row=>!hot.includes(row)),[])
 }catch(e){console.log(p.url(),(await p.locator('body').innerText()).slice(-920));throw e}
 finally{await b.close()}
})().catch(err=>{console.error(err);process.exitCode=1})
