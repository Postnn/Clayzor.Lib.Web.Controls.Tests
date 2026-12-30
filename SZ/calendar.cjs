require('./scenario.js')(async ({assert,p,field,purpose,button,ready,open,stat,reload})=>{
  // Считаем реальные обращения к IndexedDB, сохраняя исходные аргументы и результат.
  await p.addInitScript(()=>{
    window.scopeWrites=0
    const put=IDBObjectStore.prototype.put
    IDBObjectStore.prototype.put=function(...args){
      if(this.name==='drafts')window.scopeWrites++
      return put.apply(this,args)
    }
  })
  const writes=()=>p.evaluate(()=>window.scopeWrites)
  for(const type of [1,2,3,4,5]){
    await open(type,31)
    const calendar=p.locator('[data-clay-field=Due] .mud-input-adornment-icon-button')
    const start=await writes()
    const due=await field('Due').inputValue()
    // Подтверждённое название совпадает с исходным ключом. Разрешение названия при blur не означает ввод.
    await field(type===4?'Вид налога':type===5?'Плательщик':'Валюта суммы').focus()
    await calendar.evaluate(icon=>icon.addEventListener('click',()=>{
      const active=document.activeElement
      icon.dataset.focusAtClick=String(active?.tagName==='INPUT'&&active.closest('[data-clay-field]')?.dataset.clayField==='Due')
    },{once:true}))
    await calendar.click()
    assert.equal(await calendar.getAttribute('data-focus-at-click'),'true')
    await p.locator('.mud-picker-calendar:visible').first().waitFor()
    await p.keyboard.press('Escape')
    await p.locator('.mud-picker-calendar:visible').first().waitFor({state:'hidden'})
    await p.waitForFunction(()=>document.activeElement?.closest('[data-clay-field=Due]'))
    await p.waitForTimeout(280)
    assert.equal(await field('Due').inputValue(),due)
    assert.ok(await button('Применить').isDisabled())
    assert.equal(await writes(),start)
    const original=await purpose.inputValue()
    await purpose.fill('Изменение '+type)
    await p.waitForFunction(n=>window.scopeWrites>n,start)
    await p.waitForFunction(async()=> (await window.clayDraftStore.getReloadHealth()).healthy)
    await p.waitForFunction(()=>[...document.querySelectorAll('button')].some(x=>x.textContent.trim()==='Применить'&&!x.disabled))
    await button('Обновить').click()
    await p.getByText(/Уведомления обновлены/).first().waitFor()
    assert.equal(await purpose.inputValue(),'Изменение '+type)
    await reload()
    await ready()
    assert.equal(await purpose.inputValue(),original)
    assert.equal((await stat(type)).documentRequests,0)
    console.log('PASS календарь без изменения, защищённый ввод и новый владелец после F5',type)
  }
})
