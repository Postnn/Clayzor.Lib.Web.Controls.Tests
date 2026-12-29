require('./scenario.js')(async ({assert,b,p,host,field,button,choose,ready,edit,stat,go,reload})=>{
  const base=host+'/memos/'
  for(const locale of ['ru-RU','en-US']){
    const lang=await b.newContext({locale})
    await lang.route('**/*',r=>new URL(r.request().url()).origin===host?r.continue():r.abort())
    const q=await lang.newPage()
    q.setDefaultTimeout(5800)
    for(const n of [4,5]){
      await q.goto(base+'sz'+n+'.aspx?id=31')
      await q.locator('[data-document-ready=yes]').waitFor()
      const help=q.locator('.sz-period details')
      await help.locator('summary').click()
      assert.match(await help.innerText(),locale==='en-US'?/Month.01.2026/:/МС.01.2026/)
      const period=q.locator('[data-clay-field=Period] input').first()
      for(const [text,expected] of [['Year.00.2025','ГД.00.2025'],['Quarter.04.2025','КВ.04.2025'],['Month.12.2025','МС.12.2025'],['Decade.36.2025','ДК.36.2025']]){
        if(n===4){
          await edit(period,locale==='en-US'?text:expected)
          assert.equal(await period.inputValue(),expected)
        }
      }
      if(n===4){
        for(const text of ['КВ.05.2025','ДК.37.2025']){
          await edit(period,text)
          await q.getByText('Период вне допустимого диапазона.').waitFor()
          assert.equal(await period.inputValue(),text)
        }
      }
    }
    await lang.close()
    console.log('PASS справка двух налоговых форм и границы периода',locale)
  }
  const failures=[]
  p.on('response',r=>{if(r.status()>=400 && !r.url().endsWith('favicon.ico'))failures.push([r.status(),new URL(r.url()).pathname])})
  await go(base+'master.aspx')
  await p.locator('.sz-master input').first().waitFor()
  await choose('Плательщик','Альфа')
  await button('Далее').click()
  await p.locator('.sz-master[data-step="1"]').waitFor()
  await reload()
  await p.locator('.sz-master input').first().waitFor()
  for(const i of [1,2,3,4,5]){
   const page=base+'sz'+i+'.aspx?id=31'
   await go(page)
   await ready()
   assert.equal(await p.locator('base').getAttribute('href'),'/memos/')
   await reload()
   await ready()
   const calendar=p.locator('[data-clay-field=Due] .mud-input-adornment-icon-button')
   await calendar.click()
   await p.locator('.mud-picker-calendar:visible').first().waitFor()
   await p.keyboard.press('Escape')
   await p.locator('.mud-picker-calendar:visible').first().waitFor({state:'hidden'})
   await p.waitForFunction(()=>document.activeElement?.closest('[data-clay-field=Due]'))
   for(const msg of [true,false]){
     await go(page+'&prn=yes'+(msg?'&msg=yes':''))
     assert.equal(await p.locator('script,input,button').count(),0)
     assert.equal(await p.locator('.barcode').count(),1)
     assert.ok(await p.locator('.barcode').evaluate(x=>x.naturalHeight>0))
     assert.equal(await p.locator('.messages').count(),msg?1:0)
     const body=await p.locator('body').innerText()
     assert.match(body,/120/)
     assert.match(body,/Бета/)
     if(i===2){assert.match(body,/0002/);assert.match(body,/0003/)}
     if(i===3)assert.match(body,/Валюта платежа · USD/)
     if(i<3)assert.match(body,/20 ?%/)
     if(i<4)assert.match(body,/Итого 120/)
   }
   assert.equal((await stat(i)).documentRequests,0)
   console.log('PASS /memos, F5, печать, переписка включена и выключена',i)
  }
  // Стандартный зонд hot reload в Development не является ресурсом приложения.
  const hot=failures.filter(([code,path])=>code===404 && path==='/_framework/dotnet-browser-tools/hot-reload-settings.json')
  console.log('Development hot reload 404',hot.length)
  assert.deepEqual(failures.filter(row=>!hot.includes(row)),[])
})
