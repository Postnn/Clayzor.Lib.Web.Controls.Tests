require('./scenario.js')(async ({assert,p,open,field,button,invoke,stat})=>{
  // Ответ о принятии первого БИК задержан. Реальные поиск, ввод и запись черновика продолжают работать.
  await p.addInitScript(()=>{
    Object.defineProperty(window,'clayDraftStore',{configurable:true,set(store){
      Object.defineProperty(window,'clayDraftStore',{value:store,writable:true,configurable:true})
      const reconcile=store.reconcileEditorFields
      window.bicCalls=0
      store.reconcileEditorFields=async function(...args){
        if(args[3].includes('BankBic')&&++window.bicCalls===1)
          await new Promise(resolve=>window.releaseBic=resolve)
        return reconcile.apply(store,args)
      }
    }})
  })
  await invoke('chain')
  await open(1,31)
  const bic=field('BankBic')
  const account=field('Банк и счёт получателя')
  const select=async text=>{
    await bic.click()
    await bic.fill(text)
    await bic.press('Enter')
  }
  await select('017')
  await p.waitForFunction(()=>typeof window.releaseBic==='function')
  await p.getByText('У банка не указан корреспондентский счёт.').waitFor()
  assert.equal(await account.inputValue(),'0017')
  await select('018')
  assert.ok(await button('Применить').isDisabled())
  assert.equal((await stat(1)).documentRequests,0)
  await p.evaluate(()=>window.releaseBic())
  await p.waitForFunction(()=>window.bicCalls===2&&[...document.querySelectorAll('button')].some(x=>x.textContent.trim()==='Применить'&&!x.disabled))
  assert.equal(await bic.inputValue(),'018')
  assert.equal(await account.inputValue(),'0018')
  assert.equal(await p.getByText('У банка не указан корреспондентский счёт.').count(),0)
  await bic.click()
  await bic.fill('00')
  await bic.press('Escape')
  await p.waitForFunction(()=>document.querySelector('[data-clay-field=BankBic] input').value==='018')
  await button('Обновить').click()
  await p.getByText(/Уведомления обновлены/).first().waitFor()
  assert.equal(await bic.inputValue(),'018')
  assert.equal(await account.inputValue(),'0018')
  assert.equal((await stat(1)).documentRequests,0)
  console.log('PASS новый БИК во время подтверждения предыдущего, Escape и обновление без записи')
})
