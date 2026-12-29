require('./scenario.js')(async ({assert,p,host,field,purpose,button,ready,edit,decision,stat,go})=>{
  await p.addInitScript(()=>{
    Object.defineProperty(window,'clayDraftStore',{configurable:true,set(store){
      Object.defineProperty(window,'clayDraftStore',{value:store,writable:true,configurable:true})
      const read=store.readEditorScope,accept=store.reconcileEditorFields
      window.reconcileProbe={attempts:0,stored:0}
      store.readEditorScope=async function(...args){
        if(window.fault==='earlier'&&args[1]==='main'){
          window.fault=null
          await new Promise(resolve=>window.releaseRead=resolve)
        }
        return read.apply(this,args)
      }
      store.reconcileEditorFields=async function(...args){
        if(!args[3].includes('Period'))return accept.apply(this,args)
        const mode=window.fault
        window.fault=null
        window.reconcileProbe.attempts++
        if(mode==='before')throw Error('before local write')
        const result=await accept.apply(this,args)
        window.reconcileProbe.stored++
        if(mode==='after')throw Error('reply lost')
        return result
      }
    }})
  })
  for(const mode of (process.env.SZ_DELIVERY?[process.env.SZ_DELIVERY]:['earlier','before','after'])){
    await go(host+'/test/period?id=37')
    await ready()
    const original=(await stat(5)).documentRequests
    const saved=await field('Period').inputValue()
    await edit(purpose,'Назначение '+mode)
    await p.waitForFunction(async()=> (await window.clayDraftStore.getReloadHealth()).healthy)
    await p.evaluate(value=>window.fault=value,mode)
    await edit(field('Period'),'МС.01.2017')
    if(mode==='earlier'){
      await p.waitForFunction(()=>typeof window.releaseRead==='function')
      await field('Period').fill('МС.03.2010')
      await p.evaluate(()=>window.releaseRead())
      await p.waitForTimeout(520)
      assert.equal(await p.locator('.clay-confirm-message').count(),0)
      assert.equal(await field('Period').inputValue(),'МС.03.2010')
      await field('Period').press('Tab')
      await p.waitForTimeout(510)
    }else{
      await decision(false,/строка 2.*строка 6/s)
      await p.waitForTimeout(350)
      const probe=await p.evaluate(()=>window.reconcileProbe)
      assert.equal(probe.attempts,mode==='before'?2:1)
      assert.equal(probe.stored,1)
    }
    await button('Скрыть').click()
    await button('Вернуться').click()
    await ready()
    assert.equal(await field('Period').inputValue(),mode==='earlier'?'МС.03.2010':saved)
    assert.equal(await purpose.inputValue(),'Назначение '+mode)
    assert.equal((await stat(5)).documentRequests,original)
    await button('Применить').click()
    await p.waitForTimeout(700)
    assert.equal((await stat(5)).documentRequests,original+1)
    console.log('PASS сохранность принятого значения и одна следующая запись',mode)
  }
})
