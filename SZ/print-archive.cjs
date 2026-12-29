require('./scenario.js')(async ({assert,p,host,field,open,go,stat})=>{
  for(const size of [[1920,1080],[1280,720]]){
    await p.setViewportSize({width:size[0],height:size[1]})
    for(const n of [1,2,3,4,5]){
      await go(host+'/sz'+n+'.aspx?id=61&prn=yes&msg=yes')
      assert.equal(await p.locator('input,button,script').count(),0)
      assert.equal(await p.locator('.clay-document-history li').count(),20)
      assert.equal(await p.locator('.messages').count(),1)
      assert.ok(await p.locator('.barcode').evaluate(el=>el.complete&&el.naturalWidth>0))
      const text=await p.locator('body').innerText()
      assert.ok(text.includes('Я'.repeat(207)+'ЮЭЁ'))
      assert.match(text,/Начало описания.*Конец описания/s)
      assert.ok(await p.locator('main').evaluate(el=>el.scrollWidth<=el.clientWidth+1))
      if(n<=3){
        assert.match(text,/Поставка.*54[.,]00.*Таможенное оформление.*66[.,]00.*Итого 120/s)
        if(n===3)assert.doesNotMatch(text,/НДС/)
      }
      console.log('PASS длинный печатный бланк, двадцать подписей и сообщения',size[0],n)
    }
  }
  for(const n of [2,3]){
    for(const day of [3,4]){
      const id=60+day
      const first=n===2?'0002':'0004'
      const second=n===2?'0003':'0008'
      // При открытии сохранённый ключ недоступной записи показан стандартной заглушкой ClaySelect.
      // Дата, изменённая самим сотрудником, проверяется отдельно в bank.cjs.
      await open(n,id)
      assert.equal(await field('Банк и счёт получателя').inputValue(),day===3?first:(n===2?'#14':'#16'))
      assert.equal(await field('Счёт банка и корреспондент').inputValue(),day===3?(n===2?'#15':'#23'):second)
      await p.getByText(day===3?/Счёт банка получателя недоступен/:/Счёт получателя недоступен/).first().waitFor()
      await go(host+'/sz'+n+'.aspx?id='+id+'&prn=yes')
      const body=await p.locator('body').innerText()
      assert.ok(body.includes(day===3?first:second))
      assert.ok(!body.includes(day===3?second:first))
      assert.match(body,/Сведения недоступны/)
      assert.equal((await stat(n)).documentRequests,0)
      console.log('PASS дата и доступность каждого звена в печати',n,day)
    }
  }
})
