require('./scenario.js')(async ({assert,ctx,p,host,field,button,ready,open,go,stat})=>{
  const root=host+'/memos'
  const verify=async (q,n)=>{
    const address=new URL(q.url())
    assert.ok(address.pathname.startsWith('/memos/'))
    assert.equal(await q.locator('input,button,script,.messages').count(),0)
    assert.ok(await q.locator('.barcode').evaluate(el=>el.complete&&el.naturalWidth>0))
    assert.ok(await q.locator('main').evaluate(el=>el.clientWidth>=640&&el.clientWidth<=655))
    const text=await q.locator('body').innerText()
    assert.match(text,/Срок оплаты.*Сумма платежа.*Валюта платежа.*Плательщик.*Получатель/s)
    assert.match(text,/Для подписи утверждающего/)
    assert.doesNotMatch(text,/ЯЯЯЯ|Счёт банка получателя|Реквизиты банка/)
    if(n===3)assert.doesNotMatch(text,/НДС/)
    else assert.match(text,/НДС/)
    if(text.includes('Т-61')){
      assert.match(text,/Начало описания.*Конец описания/s)
      assert.match(text,/Поставка.*54[.,]00.*Таможенное оформление.*66[.,]00.*Итого 120/s)
      assert.equal(await q.locator('.clay-document-history li').count(),20)
    }else{
      assert.match(text,/Т-31/)
      assert.match(text,/Бюджет|Статья бюджета/)
    }
  }
  for(const n of [1,2,3,4,5]){
    const path=root+'/sz'+n+'.aspx?id=61'
    await go(path)
    await ready()
    await button('Печать').click()
    await p.getByText('Печатная форма с сообщениями',{exact:true}).waitFor()
    const command=p.getByText('Для подписи утверждающего',{exact:true})
    if(n>=4){
      assert.equal(await command.count(),0)
      await p.keyboard.press('Escape')
      console.log('PASS только стандартные варианты',n)
      continue
    }
    await command.waitFor()
    const popup=ctx.waitForEvent('page',{timeout:6100})
    await command.click()
    const child=await popup
    await child.locator('h2').first().waitFor()
    await child.waitForLoadState()
    await verify(child,n)
    await child.close()
    assert.equal(p.url(),path)
    assert.equal((await stat(n)).documentRequests,0)
    const legacy=root+'/V/sz'+n+'p1.aspx?Id='
    await go(legacy+'31')
    await verify(p,n)
    if(n<=2){
      await go(legacy+'65')
      const rubles=(await p.locator('body').innerText()).replace(/\s/g,'')
      assert.match(rubles,/11016[.,]00₽/)
      assert.match(rubles,/1836[.,]00₽/)
      await go(legacy+'66')
      await p.getByText('Рублёвый эквивалент не подтверждён.').first().waitFor()
    }
    for(const id of ['0','31&prn=1','32','33','34']){
      const response=await ctx.request.get(legacy+id)
      assert.ok(!response.ok())
      const text=await response.text()
      assert.doesNotMatch(text,/Альфа|Бета|Подписант|Проверка/)
    }
    console.log('PASS меню, отдельный бланк, прямой вход, недоступная карточка',n)
  }
})
