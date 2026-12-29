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
  const invoke=async key=>{
   const response=await ctx.request.post(host+'/_sz/'+key,{headers:{'X-SZ':'fixture'}})
   assert.ok(response.ok())
   return response.json()
  }
  const wait=async n=>{
    for(let i=0;i<60;i++){
      if((await stat(1)).calls>=n)return
      await p.waitForTimeout(80)
    }
    throw Error('Нет ответа выбора даты '+n)
  }
  const show=button('Пересчитать в рубли')
  const output=p.locator('.sz-conversion output')
  const mode=async label=>{
   await p.locator('[data-clay-field=Mode] .mud-select').first().click()
   await p.locator('.clay-dropdown-popover:visible').getByText(label,{exact:true}).last().click()
   await p.waitForTimeout(220)
  }
  for(const i of [1,2]){
    await open(i,31)
    await edit(field('Amount'),'100')
    await field('Валюта суммы').fill('USD')
    await field('Валюта суммы').press('Enter')
    await field('Mode').waitFor()
    for(const [label,expected,plus] of [['в рублях по курсу ЦБ РФ на день оплаты','9000,00','9180,00'],['в рублях по курсу ЦБ РФ накануне оплаты','8900,00','9078,00']]){
     await mode(label)
     await edit(field('Rate'),'')
     await show.click()
     await output.waitFor()
     assert.ok((await output.innerText()).replace(/\s/g,'').includes(expected))
     await edit(field('Rate'),'2')
     await show.click()
     await output.waitFor()
     assert.ok((await output.innerText()).replace(/\s/g,'').includes(plus))
    }
    await mode('в рублях по фиксированному курсу')
    await edit(field('Rate'),'91,1234')
    await show.click()
    await output.waitFor()
    assert.ok((await output.innerText()).replace(/\s/g,'').includes('9112,34'))
    assert.equal((await stat(i)).documentRequests,0)
    console.log('PASS режимы 0,1,2 и надбавка',i)
  }
  await invoke('rate-hold')
  const calendar=p.locator('[title="Получить курс на дату"] input:visible').first()
  await edit(calendar,'05.01.2026')
  await wait(1)
  await edit(calendar,'06.01.2026')
  await wait(2)
  await p.getByText(/Не удалось получить курс|Нет курса/).waitFor()
  assert.equal(await field('Rate').inputValue(),'')
  await edit(calendar,'05.01.2026')
  await wait(3)
  await p.waitForTimeout(310)
  assert.equal(await number('Rate'),30)
  await invoke('resume')
  await p.waitForTimeout(400)
  assert.equal(await number('Rate'),30)
  console.log('PASS устаревший курс А не принят после А → Б → А, ошибка очистила прежнее значение')
 }catch(e){console.log(p.url(),(await p.locator('body').innerText()).slice(-920));throw e}
 finally{await b.close()}
})().catch(err=>{console.error(err);process.exitCode=1})
