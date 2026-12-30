// Только специальная тестовая сборка prepare.py --base --windows, loopback и локальная сессия Windows.
const {firefox}=require('playwright-core')
const assert=require('node:assert/strict')
const port=Number(process.env.SZ_TEST_PORT)
assert.ok(Number.isInteger(port)&&port>1024&&port<65536)
const origin='http://localhost:'+port
const root=origin+'/memos'
;(async()=>{
 const b=await firefox.launch({headless:true,firefoxUserPrefs:{
  'network.negotiate-auth.trusted-uris':origin,'network.automatic-ntlm-auth.trusted-uris':origin,
  'network.negotiate-auth.delegation-uris':'','network.proxy.type':0,
  'network.websocket.enabled':false,'signon.rememberSignons':false
 }})
 try{
  const c=await b.newContext({locale:'ru-RU'})
  await c.routeWebSocket('**/*',ws=>ws.close())
  let disrupted=false,dropped=0,connections=0
  await c.route('**/*',r=>{
    const url=new URL(r.request().url())
    if(url.origin!==origin)return r.abort()
    if(url.pathname==='/memos/_blazor/negotiate')connections++
    if(disrupted&&url.pathname==='/memos/_blazor'&&r.request().method()==='GET'){
      disrupted=false
      dropped++
      return r.abort('failed')
    }
    return r.continue()
  })
  for(const name of ['master','sz1','sz2','sz3','sz4','sz5']){
    const path=root+'/'+name+'.aspx'
    const unauth=await c.request.get(path)
    assert.equal(unauth.status(),401)
    assert.match(unauth.headers()['www-authenticate'],/Negotiate/i)
    const p=await c.newPage()
    p.setDefaultTimeout(11000)
    const errors=[]
    p.on('pageerror',e=>errors.push(e.name))
    p.on('dialog',d=>d.accept())
    const ready=async()=>{
      await p.locator(name==='master'?'.sz-master input':'[data-document-ready=yes]').first().waitFor()
      await p.waitForTimeout(390)
      assert.equal(await p.locator('base').getAttribute('href'),'/memos/')
      assert.ok(await p.evaluate(()=>document.styleSheets.length>2))
    }
    const res=await p.goto(path+(name==='master'?'':'?id=31'))
    assert.equal(res.status(),200)
    await ready()
    await p.reload()
    await ready()
    const command=text=>p.getByRole('button',{name:text,exact:true}).first()
    if(name==='master'){
      await command('Далее').click()
      await p.getByText(/Выберите проверенное/).waitFor()
    }else{
      await p.locator('[data-clay-field=Due] .mud-input-adornment-icon-button').click()
      const popup=p.locator('.mud-picker-calendar:visible').first()
      await popup.waitFor()
      // Проверяем готовый календарь после установки клавиатурного обработчика, как в scenarios.cjs.
      await popup.locator('button:visible').first().waitFor()
      await p.waitForTimeout(300)
      await p.keyboard.press('Escape')
      await p.locator('.mud-picker-calendar:visible').first().waitFor({state:'hidden'})
      if(name==='sz1'){
        const purpose=p.locator('.sz-fields textarea:visible').first()
        await purpose.fill('Ввод переживает разрыв')
        await p.waitForFunction(()=>[...document.querySelectorAll('button')].some(x=>x.textContent.trim()==='Применить'&&!x.disabled))
        await p.waitForTimeout(470)
        const before=connections
        disrupted=true
        await command('Обновить').click()
        try{
          await p.waitForFunction(()=>document.querySelector('#components-reconnect-modal')?.style.display==='none',null,{timeout:22000})
        }catch(e){
          console.log('dropped',dropped,'connections',connections-before,'modal',await p.locator('#components-reconnect-modal').count())
          throw e
        }
        assert.ok(connections>before)
        assert.equal(dropped,1)
        assert.equal(await purpose.inputValue(),'Ввод переживает разрыв')
        await command('Обновить').click()
        await p.getByText(/Уведомления обновлены/).first().waitFor()
        assert.equal(await purpose.inputValue(),'Ввод переживает разрыв')
        console.log('PASS reconnect и следующая команда')
      }
    }
    assert.deepEqual(errors,[])
    console.log('PASS anonymous 401, Negotiate 200, /memos, F5 и кнопка',name)
    await p.close()
  }
 }finally{await b.close()}
})().catch(err=>{console.error(err.message.slice(0,240),err.stack?.split('\n').filter(x=>x.includes('windows-auth.js')));process.exitCode=1})
