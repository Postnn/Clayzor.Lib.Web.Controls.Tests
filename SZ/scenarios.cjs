// Только изолированная сборка prepare.py
const {firefox}=require('playwright-core')
const assert=require('node:assert/strict')
const host='http://localhost:'+Number(process.env.SZ_TEST_PORT||15573)
;(async()=>{
 const b=await firefox.launch({headless:true})
 try {
 const context=await b.newContext({locale:'ru-RU',viewport:{width:1920,height:1080}})
 await context.route('**/*',r=>new URL(r.request().url()).origin===host?r.continue():r.abort())
 const p=await context.newPage()
 p.setDefaultTimeout(4500)
 p.on('dialog',async dialog=>{
  if(dialog.type()==='beforeunload')await dialog.accept()
  else {await dialog.dismiss();throw Error('Неожиданный диалог '+dialog.type())}
 })
 p.on('pageerror',err=>console.log('error',err.message.slice(0,200)))
 p.on('console',m=>{if(m.type()==='error')console.log(m.text().slice(0,240))})
 try{
 await p.goto(host+'/master.aspx')
 await p.locator('input:visible').first().waitFor()
 await p.getByText('Далее',{exact:true}).click()
 await p.getByText(/Выберите проверенное/).waitFor()
 console.log('PASS master')
 for (let i=1;i<=5;i++){
  const route=host+'/sz'+i+'.aspx'
  await p.goto(route+'?id=31')
  await p.locator('[data-document-ready=yes]').waitFor()
  assert.equal(await p.locator('[data-section]').count(),[0,2,2,1,0,0][i])
  assert.equal(await p.locator('[data-clay-field=number]').count(),1)
  const calendar=p.locator('[data-clay-field=Due] .mud-input-adornment-icon-button')
  for(const density of ['comfortable','compact','extra-compact']){
   await p.evaluate(value=>document.documentElement.dataset.density=value,density)
   await calendar.hover()
   const height=await calendar.evaluate(el=>{
    const f=el.closest('.mud-input').getBoundingClientRect(),b=el.getBoundingClientRect()
    const svg=el.querySelector('svg').getBoundingClientRect()
    return el.matches(':hover') && b.left>=f.left && b.right<=f.right && b.top>=f.top && b.bottom<=f.bottom &&
     svg.top>=b.top && svg.bottom<=b.bottom?b.height:0
   })
   assert.ok(height>0)
   await calendar.click()
   const popup=p.locator('.mud-picker-calendar:visible').first()
   await popup.waitFor()
   await p.waitForTimeout(300)
   await p.keyboard.press('Escape')
   await popup.waitFor({state:'hidden'})
   console.log('calendar',i,density,height)
  }
  for(const width of [1920,601,600,390]){
   await p.setViewportSize({width,height:width===1920?1080:800})
   const last=p.locator('[data-clay-field=description] textarea:visible')
   const scroll=p.locator('.clay-entity-form-content')
   const rect=await scroll.boundingBox()
   await p.mouse.move(rect.x+rect.width/2,rect.y+rect.height*.8)
   await p.mouse.wheel(0,3500)
   await p.waitForTimeout(240)
   await last.focus()
   await p.keyboard.press('Shift+Tab')
   await p.keyboard.press('Tab')
   await p.waitForTimeout(180)
   const visible=await last.evaluate(el=>{
    const area=el.closest('.clay-entity-form-content'),frame=area.getBoundingClientRect()
    const box=el.getBoundingClientRect(),header=area.querySelector('.clay-document-heading').getBoundingClientRect()
    return el===document.activeElement && box.top>=Math.max(header.bottom,frame.top)-1 && box.bottom<=Math.min(frame.bottom,innerHeight)+1 &&
     [box.top+2,box.bottom-2].every(y=>document.elementFromPoint(box.left+box.width/2,y)===el)
   })
   console.log('last',i,width,visible)
   assert.ok(visible)
  }
  await p.setViewportSize({width:1920,height:1080})
  if(i<3){
   const vat=p.locator('[data-section="vat"]')
   const edit=vat.getByRole('button',{name:'Изменить',exact:true}).first()
   await edit.click()
   await p.getByRole('dialog').waitFor()
   await p.waitForFunction(()=>document.activeElement?.closest('[role=dialog]') &&
     document.querySelector('[role=dialog][data-mud-extended=true]'))
   await p.keyboard.press('Escape')
   await p.getByRole('dialog').waitFor({state:'hidden'})
   // Закрытие окна предшествует возврату управления после проверки прав родителя.
   const amount=p.locator('.clay-document[data-document-ready=yes]:not([inert]) [data-clay-field*="/vat/"] input:visible').first()
   await amount.click()
   assert.ok(await amount.evaluate(input=>input===document.activeElement))
   await amount.fill('abc')
   assert.equal(await amount.inputValue(),'abc')
   await p.getByText('Проверьте сумму строки').waitFor()
   await edit.click()
   const dialog=p.getByRole('dialog')
   await dialog.waitFor()
   await dialog.getByRole('button',{name:'OK',exact:true}).click()
   await dialog.waitFor({state:'hidden'})
   await p.getByText('Проверьте сумму строки').waitFor({state:'hidden'})
   console.log('PASS dialog',i)
  }
  console.log('PASS sz'+i)
  await p.goto(route+'?id=31&prn=yes')
  assert.equal(await p.locator('input,button,script').count(),0)
  assert.ok((await p.locator('body').innerText()).includes('Проверка'))
  console.log('PASS print'+i)
  await p.goto(route+'?id=35')
  await p.locator('[data-document-ready=yes]').waitFor()
  const history=p.locator('.clay-document-history')
  assert.equal(await history.locator('li').count(),20)
  await history.evaluate(el=>el.scrollTop=el.scrollHeight)
  assert.ok(await history.evaluate(el=>el.scrollTop>0 && el.lastElementChild.getBoundingClientRect().bottom<=el.getBoundingClientRect().bottom+1))
  console.log('PASS history',i)
 }
 }catch(e){console.log((await p.locator('body').innerText()).slice(0,400));throw e}
 }finally{await b.close()}
})().catch(e=>{console.error(e);process.exitCode=1})
