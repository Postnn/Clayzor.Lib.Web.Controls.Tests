require('./scenario.js')(async ({assert,ctx,p,host,field,button,ready,open,go,stat,invoke})=>{
  const test=process.env.SZ_REVIEW_CASE
  if(!test||test==='print'){
    for(const n of [1,4,5]){
      await go(host+'/sz'+n+'.aspx?id=61&szPrint=approval')
      await ready()
      await button('Печать').click()
      const command=p.getByText('Печатная форма с сообщениями',{exact:true})
      await command.waitFor()
      const [child]=await Promise.all([ctx.waitForEvent('page',{timeout:6100}),command.click()])
      await child.locator('.messages').waitFor({timeout:5800})
      assert.equal(await child.getByText('Для подписи утверждающего',{exact:true}).count(),0)
      await child.close()
      assert.equal((await stat(n)).documentRequests,0)
    }
    console.log('PASS посторонний параметр не меняет стандартный бланк')
  }
  if(!test||test==='hidden'){
    await invoke('paid-partial')
    await open(3,35)
    await p.getByText('Перевод 92',{exact:true}).first().waitFor()
    await p.getByText(/Не все связанные документы доступны/).first().waitFor()
    assert.equal(await p.getByText(/Остаток ·|Переплата ·/).count(),0)
    assert.equal(await button('Создать SWIFT').count(),0)
    await invoke('paid-same')
    await button('Обновить связанные документы').click()
    await p.getByText(/Остаток · 20[.,]00/).waitFor()
    assert.equal(await p.getByText(/Не все связанные документы доступны/).count(),0)
    assert.equal((await stat(3)).documentRequests,0)
    console.log('PASS неполные связанные платежи не дают фиктивного остатка')
  }
  if(!test||test==='invoice'){
    await open(1,67)
    await p.getByText(/Реализация № 46 не подписана куратором/).waitFor()
    assert.equal(await p.getByRole('button',{name:'Убрать основание № 46'}).count(),0)
    assert.ok(await button('Применить').isDisabled())
    assert.equal((await stat(1)).documentRequests,0)
    console.log('PASS отдельная архивная фактура без прямой связи с актом')
  }
  if(!test||test==='bank'){
    await invoke('chain')
    await go(host+'/sz3.aspx?id=68&prn=yes')
    const body=await p.locator('body').innerText()
    assert.ok(!body.includes('0015'))
    assert.match(body,/Сведения недоступны/)
    await open(3,68)
    assert.equal(await field('Банк и счёт получателя').inputValue(),'#16')
    assert.notEqual(await field('Счёт банка и корреспондент').inputValue(),'0015')
    await p.getByText(/Счёт банка получателя недоступен/).first().waitFor()
    assert.equal((await stat(3)).documentRequests,0)
    console.log('PASS при просроченном первом счёте чужой распорядитель второго не принимается')
  }
})
