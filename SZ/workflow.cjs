// Полный проход на тестовой сборке prepare.py. Не обращаться к рабочим приложениям.
const {firefox}=require('playwright-core')
const assert=require('node:assert/strict')
const host='http://localhost:'+Number(process.env.SZ_TEST_PORT||15573)
;(async()=>{
 const b=await firefox.launch({headless:true})
 const ctx=await b.newContext({locale:'ru-RU',viewport:{width:1920,height:1080}})
 await ctx.route('**/*',r=>new URL(r.request().url()).origin===host?r.continue():r.abort())
 const p=await ctx.newPage()
 p.setDefaultTimeout(5800)
 p.on('console',m=>{if(m.type()==='error')console.log(m.text().slice(0,200))})
 const state=async()=>await (await ctx.request.post(host+'/_sz/state',{headers:{'X-SZ':'fixture'}})).json()
 const click=async name=>{await p.getByRole('button',{name,exact:true}).first().click();await p.waitForTimeout(200)}
 const choose=async(key,label)=>{
  const box=p.locator('[data-clay-field="'+key+'"]')
  await box.locator('button').last().click()
  await p.locator('[role=listbox]:visible').getByRole('option',{name:label,exact:true}).first().click()
  await p.waitForTimeout(250)
 }
 const ready=()=>p.locator('[data-document-ready=yes]').waitFor()
 const edit=async(input,value)=>{await input.fill(value);await input.press('Tab');await p.waitForTimeout(300)}
 try{
  await p.goto(host+'/master.aspx')
  await choose('Плательщик','Альфа')
  await click('Далее')
  await p.getByText('Коммерческий платёж',{exact:true}).click()
  await click('Далее')
  await choose('Получатель','Бета')
  await click('Далее')
  await choose('Валюта платежа','RUB')
  await click('Далее')
  const createAccount=async(bank)=>{
   const popup=ctx.waitForEvent('page',{timeout:6500})
   await click('Создать счёт')
   const child=await popup
   await child.waitForURL(/receiver/)
   const query=new URL(child.url()).searchParams
   for(const [key,value] of Object.entries({id:'0',return:'1',returnFormat:'items',StoreManager:'12',_StoreType:'1',_StoreResource:'183',_StoreKeeper:bank}))
    assert.equal(query.get(key),value,key)
   const ack=(id,revision)=>child.evaluate(({id,revision})=>new Promise((resolve,reject)=>{
    const params=new URLSearchParams(location.search)
    const requestId=params.get('requestId')
    const timer=setTimeout(()=>reject(Error("Нет ответа")),5000)
    window.addEventListener('message',function receive(event){
     if(event.source!==window.opener || event.origin!==location.origin || event.data.type!=='clay-select-ack'||event.data.requestId!==requestId)return
     clearTimeout(timer)
     window.removeEventListener('message',receive)
     resolve(event.data.decision)
    })
    window.opener.postMessage({type:'clay-select-return',requestId,receipt:'a'.repeat(32),revision,
      value:[{value:id,label:'Не доверять подписи'}]},location.origin)
   }),{id,revision})
   if(bank){
    assert.equal(await ack(999,1),'Rejected')
    assert.equal(await ack(13,2),'Accepted')
    assert.equal(await ack(13,2),'Accepted')
   }
   await child.close()
   await p.waitForTimeout(500)
  }
  await createAccount(null)
  await choose('Банк','Банк')
  await click('Далее')
  await createAccount('20')
  await click('Далее')
  assert.ok((await p.locator('body').innerText()).includes('Банк · основной'))
  console.log('PASS Stores ACK')
  await click('Создать')
  await ready()
  assert.equal(new URL(p.url()).pathname,'/sz1.aspx')
  assert.equal((await state()).documentRequests,0)
  assert.equal(await p.locator('[data-clay-field=number]').count(),0)
  console.log('PASS master route',await state())
  await edit(p.locator('[data-clay-field=Due] input:visible').first(),'02.01.2026')
  await edit(p.locator('.sz-fields [data-draft-key="Amount"]:visible').first(),'120')
  const purpose=p.locator('.sz-fields textarea:visible').first()
  await edit(purpose,'Оплата по договору')
  await click('Применить')
  await p.waitForURL(/Id=1001/)
  await ready()
  assert.equal((await state()).documentRequests,1)
  assert.equal((await state()).numberCalls,1)
  const number=p.locator('[data-clay-field=number] input:visible').first()
  await number.waitFor()
  assert.equal(await number.inputValue(),'0001')
  assert.ok(await number.evaluate(el=>el.readOnly))
  await p.reload()
  await ready()
  assert.equal(await number.inputValue(),'0001')
  assert.equal(await purpose.inputValue(),'Оплата по договору')
  assert.equal(await p.locator('[data-clay-field=number]').count(),1)
  console.log('PASS creation',await state())
  for(let i=1;i<=5;i++){
   await p.goto(host+'/sz'+i+'.aspx?id=31')
   await ready()
   await edit(purpose,'Проверка изменения '+i)
   await click('Применить')
   await p.waitForTimeout(550)
   await p.reload()
   await ready()
   assert.equal(await purpose.inputValue(),'Проверка изменения '+i)
   console.log('PASS apply',i)
  }
 }catch(e){console.log(p.url(),(await p.locator('body').innerText()).slice(0,700));throw e}
 finally{await b.close()}
})().catch(err=>{console.error(err);process.exitCode=1})
