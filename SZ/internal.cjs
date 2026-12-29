require('./scenario.js')(async ({assert,p,host,button,ready,stat,go})=>{
  await go(host+'/test/sz?id=31')
  await ready()
  for(const text of ['Повтор режима','Неверная печать']){
    await p.getByText(text,{exact:true}).click()
    await p.waitForURL(/id=49/)
    await p.waitForTimeout(580)
    assert.equal(await p.locator('.sz-fields').count(),0)
    assert.equal(await p.locator('h1.clay-document-title').count(),0)
    assert.equal((await stat(1)).documentRequests,0)
    await p.getByText('Карточка А',{exact:true}).click()
    await ready()
    assert.match(await p.locator('h1.clay-document-title').innerText(),/Т-31/)
    console.log('PASS ошибочный параметр, исправление без перезапуска',text)
  }
})
