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
  const create=button('Создать поручение')
  const refresh=button('Обновить связанные документы')
  const external=async click=>{
   const popup=ctx.waitForEvent('page',{timeout:6000})
   await click()
   const child=await popup
   await child.waitForURL(/receiver/)
   return child
  }
  const params=target=>new URL(target.url()).searchParams
  await open(1,31)
  assert.equal(await p.locator('[data-row=request]').count(),0)
  await open(1,51)
  assert.ok(!await p.locator('[data-row=request] input').isEditable())
  await invoke('request-on')
  await p.reload()
  await ready()
  assert.equal(await field('Заявка').inputValue(),'Заявка 78')
  await open(1,53)
  assert.ok(!await field('Заявка').isEditable())
  const request=await external(()=>button('Открыть заявку').click())
  assert.equal(params(request).get('id'),'78')
  await request.close()
  await invoke('request-off')
  await button('Открыть заявку').click()
  await p.waitForTimeout(500)
  assert.equal(ctx.pages().length,1)
  console.log('PASS нет роли, разрешённая заявка, отзыв доступа')
  for(const mode of [11,21,12,22]){
    const single=mode%10===1
    await invoke((single?'single-':'multiple-')+mode)
    await open(1,35)
    await create.waitFor()
    if(single){
      await invoke('child')
      await create.click()
      await p.getByText('Документ или условия перехода изменились. Обновите список.').waitFor()
      assert.equal(ctx.pages().length,1)
      await refresh.click()
      await p.getByText('Платёж 79',{exact:true}).first().waitFor()
      assert.equal(await create.count(),0)
      await invoke('single-'+mode)
      await refresh.click()
      await create.waitFor()
    }
    const child=await external(()=>create.click())
    const query=params(child)
    assert.equal(query.get('docid'),'35')
    assert.equal(query.get('source'),'test')
    assert.equal(query.get('fieldId'),single?'50':null)
    assert.ok(query.has('_clayParentRefresh'))
    assert.equal(await child.evaluate(()=>opener.clayFormWindow.refreshOpenedChild(window,'unrelated')),false)
    await child.close()
    if(!single){
      const other=await external(()=>choose('Связать существующий документ','Платёж 79'))
      const accepted=params(other)
      assert.equal(accepted.get('docid'),'35')
      assert.equal(accepted.get('fieldId'),'50')
      assert.equal(accepted.get('Id'),'79')
      await invoke('child')
      await invoke('probe-fail')
      assert.equal(await other.evaluate(()=>opener.clayFormWindow.refreshOpenedChild(window,new URL(location.href).searchParams.get('_clayParentRefresh'))),false)
      await p.getByText('Платёж 79',{exact:true}).first().waitFor({state:'hidden'})
      assert.equal(await other.evaluate(()=>opener.clayFormWindow.refreshOpenedChild(window,new URL(location.href).searchParams.get('_clayParentRefresh'))),true)
      await p.getByText('Платёж 79',{exact:true}).first().waitFor()
      await other.close()
    }
    assert.equal((await stat(1)).documentRequests,0)
    console.log('PASS режим связей',mode)
  }
 }catch(e){console.log(p.url(),(await p.locator('body').innerText()).slice(-920));throw e}
 finally{await b.close()}
})().catch(err=>{console.error(err);process.exitCode=1})
