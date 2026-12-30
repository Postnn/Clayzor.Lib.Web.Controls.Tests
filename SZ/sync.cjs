require('./scenario.js')(async({assert,p,host,field,purpose,button,ready,edit,decision,stat,go,number})=>{
  const show=async path=>{await go(host+'/test/'+path);await ready()}
  const remount=async()=>{
    await button('Скрыть').click()
    await button('Вернуться').click()
    await ready()
  }
  const test=process.env.SZ_REPLAY_CASE
  if(!test||test==='period'){
    await show('period?id=37')
    await edit(field('Reg2'),'024')
    await edit(field('Sum2'),'24')
    await edit(field('Period'),'МС.01.2017')
    await decision(true,/строка 2.*строка 6/s)
    assert.equal(await field('Reg2').inputValue(),'')
    await remount()
    assert.equal(await field('Reg2').inputValue(),'')
    assert.ok(!await number('Sum2'))
    assert.equal(await field('Period').inputValue(),'МС.01.2017')
    console.log('PASS очищенные по согласию взносы не возвращаются')
  }
  if(!test||test==='single'){
    await show('single?parentID=31')
    await edit(field('Kbk'),'0123')
    await edit(purpose,'Старое назначение')
    await button('Единый налоговый платёж').click()
    await decision(true,/реквизиты платежа/)
    await remount()
    assert.equal(await field('Kbk').inputValue(),'999 0 00 00000 00 0000 010')
    assert.equal(await purpose.inputValue(),'ЕНП · проверка')
    assert.ok(!await field('Kbk').isEditable())
    console.log('PASS современный шаблон после восстановления')
  }
  if(!test||test==='previous'){
    await show('period?id=40')
    await edit(field('Reg1'),'0123')
    await edit(field('Oktmo'),'01234567')
    await edit(purpose,'Не трогать это назначение')
    await button('Заполнить из предыдущей записки').click()
    await decision(true,/Перенести получателя/)
    await remount()
    assert.equal(await field('Reg1').inputValue(),'001')
    assert.equal(await field('Oktmo').inputValue(),'00123456')
    assert.equal(await purpose.inputValue(),'Не трогать это назначение')
    console.log('PASS замена утверждённых полей из предыдущей СЗ')
  }
  if(!test||test==='lookup'){
    await show('sz?id=31')
    await edit(purpose,'Свой текст')
    await field('Получатель').fill('Гам')
    await p.locator('[data-clay-field=Получатель] button').last().click()
    await p.getByRole('option',{name:'Гамма',exact:true}).click()
    await p.waitForFunction(()=>document.querySelector('[data-clay-field=RecipientInn] input').value==='333')
    await remount()
    assert.equal(await field('Получатель').inputValue(),'Гамма')
    assert.equal(await field('RecipientInn').inputValue(),'333')
    assert.equal(await purpose.inputValue(),'Свой текст')
    console.log('PASS после подтверждения ключа не возвращается поисковый запрос')
  }
  if(!test||test==='purpose'){
    await show('sz?id=31')
    await edit(purpose,'Старое назначение')
    await p.getByText('заполнить н/п',{exact:true}).click()
    await decision(true,/Заменить введённое назначение/)
    const value=await purpose.inputValue()
    assert.match(value,/Оплата/)
    await remount()
    assert.equal(await purpose.inputValue(),value)
    console.log('PASS согласованное автозаполнение назначения')
  }
  for(const form of [1,4,5])assert.equal((await stat(form)).documentRequests,0)
})
