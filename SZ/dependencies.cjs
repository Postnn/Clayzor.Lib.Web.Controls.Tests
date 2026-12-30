require('./scenario.js')(async ({assert,p,host,field,purpose,button,ready,open,choose,stat,invoke,edit,decision,number,reload})=>{
  const vat=p.locator('[data-section=vat]')
  const budget=p.locator('[data-section=budget]')
  const items=section=>section.locator('[data-clay-field*="/"] input:visible')
  const mode=process.env.SZ_DEPENDENT
  if(!mode||mode==='invoice'){
    for(const [form,key] of [[1,74],[2,550],[3,176]]){
      await open(form,31)
      const note='Ручное назначение '+form
      await edit(purpose,note)
      for(const reason of ['mixed-invoice','hidden-invoice']){
        await invoke(reason)
        await choose('Basis'+key,'Фактура 48')
        await decision(true,/Добавить сумму/)
        await p.getByText(reason==='mixed-invoice'?/У фактуры и реализации разные стороны или валюты/:/Основание недоступно или не разрешено/).first().waitFor()
        assert.equal(await number('Amount'),120)
        assert.equal(await purpose.inputValue(),note)
        assert.equal(await p.getByRole('button',{name:/Убрать (основание|фактуру)/}).count(),0)
        assert.equal(await items(vat).count(),form===3?0:1)
        if(form!==3)assert.equal(Number((await items(vat).first().inputValue()).replace(',','.')),120)
        assert.equal((await stat(form)).documentRequests,0)
        await invoke('refresh-choices')
      }
      console.log('PASS второй документ другой валюты или без ЭФ, родитель цел',form)
    }
  }
  if(!mode||mode==='budget'){
    for(const [form,key] of [[1,63],[2,549],[3,175]]){
      await open(form,0)
      await choose('Basis'+key,'Договор 44')
      await edit(field('Amount'),'120')
      await invoke('off-budget')
      const dlg=p.locator('.mud-dialog:visible').last()
      await button('Добавить позицию бюджета').click()
      await dlg.waitFor()
      await p.waitForFunction(()=>document.activeElement?.closest('[role=dialog]') &&
        document.querySelector('[role=dialog][data-mud-extended=true]'))
      const sum=dlg.locator('input:visible').last()
      assert.equal(Number((await sum.inputValue()).replace(',','.')),120)
      assert.ok(!await sum.isEditable())
      assert.ok(await dlg.locator('input:visible').first().evaluate(x=>document.activeElement===x))
      await dlg.getByRole('button',{name:'Открыть список'}).click()
      await dlg.getByRole('option',{name:'Смежная статья'}).waitFor()
      await invoke('moved-budget')
      await dlg.getByRole('option',{name:'Смежная статья'}).click()
      await dlg.getByText('Выбор устарел. Повторите поиск.').waitFor()
      assert.ok(await dlg.getByRole('button',{name:'OK',exact:true}).isDisabled())
      await dlg.getByRole('button',{name:'Открыть список'}).click()
      await dlg.getByRole('option',{name:'Поставка',exact:true}).click()
      await dlg.getByRole('button',{name:'OK',exact:true}).click()
      await dlg.waitFor({state:'hidden'})
      await button('Удалить позицию бюджета').click()
      await decision(true,/Удалить строку/)
      assert.equal(await items(vat).count(),0)
      assert.equal(await button('Изменить позицию бюджета').count(),0)
      assert.equal(await number('Amount'),120)
      assert.equal((await stat(form)).documentRequests,0)
      console.log('PASS 120 заблокировано, чужая статья отклонена, выбор и удаление',form)
    }
  }
  if(!mode||mode==='previous'){
    const copy=button('Заполнить из предыдущей записки')
    await open(5,0)
    assert.ok(await copy.isDisabled())
    await open(5,40)
    for(const reason of ['missing-previous','self-previous','other-payer','wrong-type','future-previous','closed-previous']){
      await invoke(reason)
      await copy.click()
      await p.getByText(['missing-previous','self-previous'].includes(reason)?/Нет доступной предыдущей/:/Изменились предыдущая записка/).waitFor()
      assert.equal(await field('Reg1').inputValue(),'0987')
      assert.equal(await number('Sum1'),35)
      assert.equal(await purpose.inputValue(),'Свой текст')
      assert.equal((await stat(5)).documentRequests,0)
      await reload()
      await ready()
    }
    await invoke('same-day')
    await copy.click()
    await decision(true,/Перенести получателя/)
    assert.equal(await field('Reg1').inputValue(),'073')
    assert.equal(await number('Sum1'),35)
    assert.equal(await purpose.inputValue(),'Свой текст')
    assert.equal((await stat(5)).documentRequests,0)
    console.log('PASS отказы предыдущей СЗ и повторная проверка цели')
  }
})
