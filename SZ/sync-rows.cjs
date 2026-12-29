require('./scenario.js')(async({assert,p,host,field,purpose,button,ready,edit,decision,stat,go,number})=>{
  await p.addInitScript(()=>{
    Object.defineProperty(window,'clayDraftStore',{configurable:true,set(store){
      Object.defineProperty(window,'clayDraftStore',{value:store,writable:true,configurable:true})
      const create=store.registerRam
      store.registerRam=async function(...args){
        const result=await create.apply(this,args)
        window.testDraft=result.registrationId
        return result
      }
    }})
  })
  const raw=()=>p.evaluate(async()=>(await window.clayDraftStore.readRebaseState(window.testDraft,'main')).rawKeys)
  const vat=p.locator('[data-section=vat]')
  const budget=p.locator('[data-section=budget]')
  const cells=section=>section.locator('[data-clay-field*="/"] input:visible')
  const value=async(section,i=0)=>Number((await cells(section).nth(i).inputValue()).replace(',','.'))
  const render=async()=>{
    await button('Скрыть').click()
    await button('Вернуться').click()
    await ready()
  }
  await go(host+'/test/sz?id=49')
  await ready()
  await edit(cells(budget).first(),'55')
  await edit(cells(vat).first(),'70')
  await edit(field('Amount'),'129')
  assert.ok((await raw()).some(k=>k.includes('/vat/')))
  await vat.getByRole('button',{name:'Изменить',exact:true}).first().click()
  const modal=p.locator('.mud-dialog:visible').last()
  await modal.waitFor()
  await p.waitForFunction(()=>document.activeElement?.closest('[role=dialog]') &&
    document.querySelector('[role=dialog][data-mud-extended=true]'))
  await edit(modal.locator('input:visible').last(),'80')
  await modal.getByRole('button',{name:'OK',exact:true}).click()
  await modal.waitFor({state:'hidden'})
  await p.waitForTimeout(470)
  assert.equal(await number('Amount'),140)
  assert.equal(await value(vat),80)
  assert.ok(!(await raw()).some(k=>k.includes('/vat/')||k==='data:Amount:0'))
  await render()
  assert.ok(!(await raw()).some(k=>k.includes('/vat/')||k==='data:Amount:0'))
  assert.equal(await value(vat),80)
  assert.equal(await number('Amount'),140)
  assert.equal(await value(budget),55)
  console.log('PASS тот же владелец, сумма по НДС 80+60, ввод бюджета сохранён')
  await edit(cells(vat).last(),'ошибка')
  await vat.getByRole('button',{name:'Удалить',exact:true}).last().click()
  await decision(true,/Удалить строку/)
  assert.ok(!(await raw()).some(k=>k.includes('/vat/')||k==='data:Amount:0'))
  await render()
  assert.ok(!(await raw()).some(k=>k.includes('/vat/')||k==='data:Amount:0'))
  assert.equal(await cells(vat).count(),1)
  assert.equal(await value(vat),80)
  assert.equal(await number('Amount'),80)
  assert.equal(await value(budget),55)
  assert.equal((await stat(1)).documentRequests,0)
  console.log('PASS удаление строки с непринятым вводом не портит соседнюю секцию')
})
