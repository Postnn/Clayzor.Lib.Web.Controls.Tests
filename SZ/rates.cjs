require('./scenario.js')(async ({assert,p,field,button,open,edit,stat,number,invoke})=>{
  const wait=async n=>{
    for(let i=0;i<60;i++){
      if((await stat(1)).calls>=n)return
      await p.waitForTimeout(80)
    }
    throw Error('Нет ответа выбора даты '+n)
  }
  const show=button('Пересчитать в рубли')
  const output=p.locator('.sz-conversion output')
  const mode=async label=>{
   await p.locator('[data-clay-field=Mode] .mud-select').first().click()
   await p.locator('.clay-dropdown-popover:visible').getByText(label,{exact:true}).last().click()
   await p.waitForTimeout(220)
  }
  for(const i of [1,2]){
    await open(i,31)
    await edit(field('Amount'),'100')
    await field('Валюта суммы').fill('USD')
    await field('Валюта суммы').press('Enter')
    await field('Mode').waitFor()
    for(const [label,expected,plus] of [['в рублях по курсу ЦБ РФ на день оплаты','9000,00','9180,00'],['в рублях по курсу ЦБ РФ накануне оплаты','8900,00','9078,00']]){
     await mode(label)
     await edit(field('Rate'),'')
     await show.click()
     await output.waitFor()
     assert.ok((await output.innerText()).replace(/\s/g,'').includes(expected))
     await edit(field('Rate'),'2')
     await show.click()
     await output.waitFor()
     assert.ok((await output.innerText()).replace(/\s/g,'').includes(plus))
    }
    await mode('в рублях по фиксированному курсу')
    await edit(field('Rate'),'91,1234')
    await show.click()
    await output.waitFor()
    assert.ok((await output.innerText()).replace(/\s/g,'').includes('9112,34'))
    assert.equal((await stat(i)).documentRequests,0)
    console.log('PASS режимы 0,1,2 и надбавка',i)
  }
  await invoke('rate-hold')
  const calendar=p.locator('[title="Получить курс на дату"] input:visible').first()
  await edit(calendar,'05.01.2026')
  await wait(1)
  await edit(calendar,'06.01.2026')
  await wait(2)
  await p.getByText(/Не удалось получить курс|Нет курса/).waitFor()
  assert.equal(await field('Rate').inputValue(),'')
  await edit(calendar,'05.01.2026')
  await wait(3)
  await p.waitForTimeout(310)
  assert.equal(await number('Rate'),30)
  await invoke('resume')
  await p.waitForTimeout(400)
  assert.equal(await number('Rate'),30)
  console.log('PASS устаревший курс А не принят после А → Б → А, ошибка очистила прежнее значение')
})
