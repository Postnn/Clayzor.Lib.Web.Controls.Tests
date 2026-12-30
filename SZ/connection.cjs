require('./scenario.js')(async ({assert,p,purpose,button,ready,open,stat,reload})=>{
  const sockets=[]
  await p.routeWebSocket(/\/_blazor\?/,channel=>{
    const server=channel.connectToServer()
    sockets.push({channel,server})
  })
  // Браузер принял безопасный запрос состояния, ответ на старом соединении ещё не отправлен.
  await p.addInitScript(()=>{
    Object.defineProperty(window,'clayDraftStore',{configurable:true,set(store){
      Object.defineProperty(window,'clayDraftStore',{value:store,writable:true,configurable:true})
      for(const key of ['readEditorCloseState','readEditorScope']){
        const read=store[key]
        store[key]=async function(...args){
          const result=await read.apply(store,args)
          if(window.holdRead===key){
            window.holdRead=null
            await new Promise(resolve=>window.releaseRead=resolve)
          }
          return result
        }
      }
    }})
  })
  for(const mode of (process.env.SZ_DISCONNECT?[process.env.SZ_DISCONNECT]:['refresh','apply','clean'])){
    await open(1,31)
    const previous=await stat(1)
    const original=await purpose.inputValue()
    const value='Ввод переживает разрыв '+mode
    await purpose.fill(value)
    await p.waitForFunction(()=>[...document.querySelectorAll('button')].some(x=>x.textContent.trim()==='Применить'&&!x.disabled))
    await p.waitForFunction(async()=> (await window.clayDraftStore.getReloadHealth()).healthy)
    await p.evaluate(key=>window.holdRead=key,mode==='clean'?'readEditorScope':'readEditorCloseState')
    if(mode==='clean')await purpose.fill(original)
    else await button(mode==='apply'?'Применить':'Обновить').click()
    await p.waitForFunction(()=>typeof window.releaseRead==='function')
    const count=sockets.length
    const connection=sockets.at(-1)
    await connection.channel.close({code:4000,reason:'document-connection-test'})
    await connection.server.close({code:4000,reason:'document-connection-test'})
    await p.waitForFunction(()=>document.querySelector('#components-reconnect-modal')?.style.display==='none',null,{timeout:15000})
    assert.ok(sockets.length>count)
    if(mode==='clean'){
      assert.equal(await purpose.inputValue(),original)
      await purpose.fill(value)
      await p.waitForFunction(()=>[...document.querySelectorAll('button')].some(x=>x.textContent.trim()==='Применить'&&!x.disabled))
    }
    assert.equal(await purpose.inputValue(),value)
    await button('Обновить').click()
    await p.getByText(/Уведомления обновлены/).first().waitFor()
    await p.evaluate(()=>window.releaseRead())
    await p.waitForTimeout(510)
    assert.equal(await purpose.inputValue(),value)
    assert.equal((await stat(1)).documentRequests,previous.documentRequests)
    assert.ok(await button('Применить').isEnabled())
    await button('Применить').click()
    await p.waitForTimeout(710)
    const after=await stat(1)
    assert.equal(after.documentRequests-previous.documentRequests,1)
    assert.equal(after.coreWrites-previous.coreWrites,1)
    await reload()
    await ready()
    assert.equal(await purpose.inputValue(),value)
    console.log('PASS обрыв чтения, обновление до прежнего ответа, одна запись после F5',mode)
  }
})
