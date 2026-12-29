require('./scenario.js')(async({assert,p,host,field,purpose,button,ready,edit,decision,stat,go,number})=>{
  // Приостанавливается только доставка результата явного решения. Поля и транспорт редактора настоящие.
  await p.addInitScript(()=>{
    Object.defineProperty(window,'clayDraftStore',{configurable:true,set(store){
      Object.defineProperty(window,'clayDraftStore',{value:store,writable:true,configurable:true})
      const reconcile=store.reconcileEditorFields
      store.reconcileEditorFields=async function(...args){
        if(window.hold && args[3].includes('Period')){
          window.hold=false
          await new Promise(resolve=>window.releaseDecision=resolve)
        }
        return reconcile.apply(store,args)
      }
    }})
  })
  await go(host+'/test/period?id=37')
  await ready()
  await edit(field('Reg2'),'024')
  await p.evaluate(()=>window.hold=true)
  await edit(field('Period'),'МС.01.2017')
  await decision(true,/строка 2.*строка 6/s)
  await p.waitForFunction(()=>typeof window.releaseDecision==='function')
  await field('Reg2').fill('Новая запись')
  await purpose.fill('Правка при ожидании')
  await p.evaluate(()=>window.releaseDecision())
  await p.waitForTimeout(570)
  await button('Скрыть').click()
  await button('Вернуться').click()
  await ready()
  assert.equal(await field('Period').inputValue(),'МС.01.2017')
  assert.equal(await field('Reg2').inputValue(),'Новая запись')
  assert.equal(await purpose.inputValue(),'Правка при ожидании')
  assert.equal((await stat(5)).documentRequests,0)
  await edit(field('Sum2'),'20')
  await button('Применить').click()
  await p.waitForTimeout(610)
  assert.equal((await stat(5)).documentRequests,1)
  console.log('PASS поздний ввод при замене периода пережил возврат, следующая команда одна')
})
