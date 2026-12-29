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
  }
  for(const form of [4,5]){
    await open(form,31)
    for(const text of ['','000000000','0012345А','00123456','00123456789']){
      const before=await stat(form)
      await edit(field('Oktmo'),text)
      assert.equal(await field('Oktmo').inputValue(),text)
      if(text!==''){
        assert.equal(await p.getByText('Укажите 8 или 11 цифр ОКТМО.').count(),text.length===9||text.includes('А')?1:0)
      }
      if(text==='00123456')continue
      await button('Применить').click()
      await p.waitForTimeout(540)
      const now=await stat(form)
      assert.equal(now.documentRequests-before.documentRequests,text==='00123456789'?1:0)
      assert.equal(await field('Oktmo').inputValue(),text)
    }
    console.log('PASS территориальные коды',form)
  }
  await open(4,'0&parentID=31')
  assert.equal(await field('Due').inputValue(),'')
  assert.equal(await p.locator('[data-clay-field=number]').count(),0)
  assert.equal(await field('Oktmo').inputValue(),'00123456789')
  await edit(purpose,'Новый текст')
  await button('Обновить').click()
  await p.waitForTimeout(270)
  assert.equal(await purpose.inputValue(),'Новый текст')
  for(const id of [33,34]){
    await p.goto(host+'/sz4.aspx?parentID='+id)
    await button('Обновить').waitFor()
    assert.equal(await p.locator('.sz-fields').count(),0)
  }
  await open(4,52)
  assert.equal(await purpose.inputValue(),'Архивный налог')
  assert.equal(await field('Kbk').inputValue(),'Старый')
  assert.equal(await button('Единый налоговый платёж').count(),0)
  assert.equal(await number('Amount'),120)
  assert.ok(!await field('Kbk').isEditable())
  await edit(field('Amount'),'123')
  await button('Применить').click()
  await p.waitForTimeout(540)
  await p.reload()
  await ready()
  assert.equal(await number('Amount'),123)
  assert.equal(await field('Kbk').inputValue(),'Старый')
  assert.equal(await purpose.inputValue(),'Архивный налог')
  console.log('PASS копирование без дат, отказ в чтении, исторический налог')
  await open(5,40)
  const copy=button('Заполнить из предыдущей записки')
  await copy.click()
  await p.locator('.clay-confirm-message').waitFor()
  await invoke('stale-previous')
  await decision(true,/Перенести получателя/)
  await p.getByText(/Изменились предыдущая записка/).waitFor()
  assert.equal(await field('Reg1').inputValue(),'0987')
  await invoke('regular-previous')
  await p.reload()
  await ready()
  await copy.click()
  await p.locator('.clay-confirm-message').waitFor()
  await invoke('expired')
  await decision(true,/Перенести получателя/)
  await p.getByText(/Изменились предыдущая записка/).waitFor()
  assert.equal(await field('Reg1').inputValue(),'0987')
  assert.equal(await number('Sum1'),35)
  assert.equal(await purpose.inputValue(),'Свой текст')
  console.log('PASS за время подтверждения сменились предыдущая записка либо срок счёта')
 }catch(e){console.log(p.url(),(await p.locator('body').innerText()).slice(-920));throw e}
 finally{await b.close()}
})().catch(err=>{console.error(err);process.exitCode=1})
