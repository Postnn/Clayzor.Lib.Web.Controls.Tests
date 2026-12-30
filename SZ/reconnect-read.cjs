require('./scenario.js')(async ({assert,p,purpose,button,ready,open,stat,reload})=>{
  const sockets=[]
  await p.routeWebSocket(/\/_blazor\?/,channel=>{
    sockets.push({channel,server:channel.connectToServer()})
  })
  // Задержка до сравнения с сервером. Само чтение и проверки доступа остаются штатными.
  await p.addInitScript(()=>{
    Object.defineProperty(window,'clayDraftStore',{configurable:true,set(store){
      Object.defineProperty(window,'clayDraftStore',{value:store,writable:true,configurable:true})
      const read=store.readEditorCloseState
      store.readEditorCloseState=async function(...args){
        const result=await read.apply(this,args)
        if(window.holdReading){
          window.holdReading=false
          throw Error('Разовая ошибка чтения при возврате')
        }
        return result
      }
    }})
  })
  await open(1,31)
  await purpose.fill('Ввод во время сверки')
  await p.waitForFunction(()=>[...document.querySelectorAll('button')].some(x=>x.textContent.trim()==='Применить'&&!x.disabled))
  await p.waitForFunction(async()=> (await window.clayDraftStore.getReloadHealth()).healthy)
  await p.evaluate(()=>window.holdReading=true)
  await sockets[0].channel.close({code:4000,reason:'document-connection-test'})
  await sockets[0].server.close({code:4000,reason:'document-connection-test'})
  await p.waitForFunction(()=>document.querySelector('#components-reconnect-modal')?.style.display==='none'&&!window.holdReading,null,{timeout:15000})
  assert.ok(sockets.length>1)
  await p.waitForTimeout(450)
  await button('Обновить').click()
  await p.getByText(/Уведомления обновлены/).first().waitFor()
  await p.waitForTimeout(250)
  assert.equal(await purpose.inputValue(),'Ввод во время сверки')
  assert.equal(await p.getByText(/перезапись заблокирована/).count(),0)
  assert.equal((await stat(1)).documentRequests,0)
  await button('Применить').click()
  await p.waitForTimeout(740)
  assert.equal((await stat(1)).coreWrites,1)
  await reload()
  await ready()
  assert.equal(await purpose.inputValue(),'Ввод во время сверки')
  console.log('PASS после однократного отказа чтения ввод остался и следующая команда записала один раз')
})
