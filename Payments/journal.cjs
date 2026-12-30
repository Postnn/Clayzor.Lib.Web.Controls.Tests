// Проверка фильтра на изолированном стенде с доступным ПП за известную дату.
// PY176_JOURNAL = код организации,код БК,дд.мм.гггг. Не нажимает кнопки обмена.
const {firefox}=require('playwright-core')
const assert=require('node:assert/strict')
const origin='http://localhost:5032'
const [org,client,day]=(process.env.PY176_JOURNAL||'').split(',')
assert.ok([org,client].every(x=>/^[1-9]\d*$/.test(x)) && /^\d{2}\.\d{2}\.\d{4}$/.test(day),'Укажите три параметра синтетического журнала')
;(async()=>{
 const b=await firefox.launch({headless:true,firefoxUserPrefs:{
  'network.negotiate-auth.trusted-uris':origin,'network.automatic-ntlm-auth.trusted-uris':origin,
  'network.negotiate-auth.delegation-uris':'','network.proxy.type':0,
  'network.websocket.enabled':false,'signon.rememberSignons':false
 }})
 try{
  const c=await b.newContext({locale:'ru-RU',viewport:{width:1366,height:768}})
  await c.routeWebSocket('**/*',ws=>ws.close())
  await c.route('**/*',r=>new URL(r.request().url()).origin===origin?r.continue():r.abort())
  const p=await c.newPage()
  const exceptions=[]
  p.on('pageerror',e=>exceptions.push(e.name))
  p.setDefaultTimeout(11000)
  const button=name=>p.getByRole('button',{name,exact:true}).first()
  const show=button('Показать'),send=button('Выгрузить')
  const dates=p.locator('.filter [data-clay-picker-kind=date]')
  const lines=p.locator('tbody tr')
  const view=async()=>{
   await show.click()
   await lines.first().waitFor()
   await p.waitForFunction(()=>document.querySelector('.pager')?.textContent.includes('Выбрано'))
   assert.ok(await send.isEnabled(),'у тестового БК требуется хотя бы одно новое доступное ПП')
  }
  const input=async(field,value)=>{
   await field.focus()
   await field.press('Control+a')
   await field.press('Backspace')
   if(value)await field.pressSequentially(value,{delay:20})
   await field.press('Tab')
  }
  await p.goto(origin+'/BC/default.aspx?orgid='+org+'&bcid='+client)
  await p.locator('.filter input[type=hidden]').nth(1).waitFor({state:'attached'})
  for(const field of await dates.all())if(await field.inputValue()!==day)await input(field,day)
  await view()
  for(const field of await dates.all()){
   await input(field,'31.11.2026')
   await p.locator('.filter input[aria-invalid=true]').first().waitFor()
   assert.equal(await lines.count(),0,'старые строки при ошибке даты')
   assert.equal(await send.isEnabled(),false)
   await show.click()
   await p.waitForFunction(()=>document.querySelector('.bank')?.innerText.includes('период') && !document.querySelector('.pager'))
   assert.equal(await lines.count(),0,'выполнен поиск по старой дате')
   await input(field,day.replaceAll('.',''))
   await view()
   await input(field,'')
   await show.click()
   await p.waitForFunction(()=>document.querySelector('.bank')?.innerText.includes('период') && !document.querySelector('.pager'))
   await input(field,day)
   await view()
   console.log('Граница проверена. Строк',await lines.count())
  }
  // Две ошибки одновременно. Повторный выбор того же дня должен снять только свою.
  for(const field of await dates.all())await input(field,'31.11.2026')
  const invalid=p.locator('.filter input[aria-invalid=true]')
  await invalid.nth(1).waitFor()
  const key=day.split('.').reverse().join('')
  for(const i of [0,1]){
   await p.locator('.filter button[aria-label=Open]').nth(i).click()
   await p.locator('.clay-calendar-day-'+key).filter({visible:true}).first().click()
   await p.waitForFunction(([index,value])=>{
    const d=document.querySelectorAll('.filter [data-clay-picker-kind=date]')[index]
    return d.value===value && d.getAttribute('aria-invalid')!=='true'
   },[i,day])
   if(!i){
    assert.equal(await invalid.count(),1)
    await show.click()
    await p.waitForFunction(()=>document.querySelector('.bank')?.innerText.includes('период') && !document.querySelector('.pager'))
   }
  }
  await view()
  await input(dates.nth(1),'31.11.2026')
  await button('День').click()
  await p.waitForFunction(()=>{
   const inputs=document.querySelectorAll('.filter [data-clay-picker-kind=date]')
   return inputs.length===2 && inputs[0].value && inputs[0].value===inputs[1].value && !document.querySelector('.filter input[aria-invalid=true]')
  })
  assert.equal(await lines.count(),0)
  assert.deepEqual(exceptions,[])
  console.log('День и сброс выбора проверены')
 }finally{await b.close()}
})().catch(e=>{console.error(e.message.slice(0,480));process.exitCode=1})
