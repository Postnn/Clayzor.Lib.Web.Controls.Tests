// Редактор позиции, подтверждение и отмена используют одни параметры окна ЭФ.
require('./scenario.js')(async ({assert,p,open,button,purpose,stat,edit,ready,go,host})=>{
  await p.addInitScript(()=>{
    document.addEventListener('keydown',e=>{
      const dialog=document.querySelector('.mud-dialog:has(.sz-lookup)')
      if(dialog && e.key==='Escape')window.positionEscape=dialog.contains(e.target)
    },true)
  })
  const dlg=p.locator('.mud-dialog:visible').last()
  const vat=p.locator('[data-section=vat]')
  const title=dlg.locator('.mud-dialog-title').first()
  const selectRow=async()=>{
    await vat.getByRole('button',{name:'Изменить',exact:true}).first().click()
    await dlg.waitFor()
  }
  const visible=async ()=>{
    await p.waitForFunction(()=>{
      const x=document.querySelector('.mud-dialog.clay-document-dialog')
      if(!x)return false
      const r=x.getBoundingClientRect()
      return r.left>=-1&&r.top>=-1&&r.right<=innerWidth+1&&r.bottom<=innerHeight+1
    })
    for(const node of [title,dlg.getByRole('button',{name:'OK',exact:true}),dlg.getByRole('button',{name:'Отмена',exact:true})]){
      assert.ok(await node.evaluate(x=>{
        const r=x.getBoundingClientRect()
        return x.contains(document.elementFromPoint(r.left+r.width/2,r.top+r.height/2))
      }))
    }
  }
  const close=async()=>{
    await p.keyboard.press('Escape')
    await dlg.waitFor({state:'hidden'})
  }
  await p.setViewportSize({width:1920,height:1000})
  await open(1,31)
  await selectRow()
  await p.waitForFunction(()=>document.querySelector('.mud-dialog[data-mud-extended=true]')?.style.position==='absolute')
  await visible()
  const old=await title.boundingBox()
  await p.mouse.move(old.x+92,old.y+20)
  await p.mouse.down()
  await p.mouse.move(old.x+487,old.y+229,{steps:10})
  await p.mouse.up()
  await p.waitForTimeout(330)
  const moved=await title.boundingBox()
  assert.ok(moved.x-old.x>200&&moved.y-old.y>100)
  await p.setViewportSize({width:390,height:600})
  await visible()
  for(const key of ['Tab','Shift+Tab']){
    await p.keyboard.press(key)
    assert.ok(await dlg.evaluate(x=>x.contains(document.activeElement)))
  }
  await close()
  assert.equal((await stat(1)).documentRequests,0)
  await selectRow()
  await p.waitForTimeout(350)
  await visible()
  await close()
  console.log('PASS перенос и сужение 1920 → 390, доступность кнопок, Tab и Escape')
  await p.setViewportSize({width:1280,height:870})
  for(const delay of [0,320]){
    await selectRow()
    if(delay)await p.waitForTimeout(delay)
    await close()
    assert.equal(await p.evaluate(()=>window.positionEscape),true)
    await go(host+'/sz2.aspx?id=31')
    await ready()
    await p.waitForTimeout(780)
    assert.equal((await stat(1)).documentRequests,0)
    await open(1,31)
  }
  await edit(purpose,'После закрытия строки')
  await button('Отмена').click()
  await dlg.waitFor()
  await p.waitForTimeout(330)
  await p.setViewportSize({width:390,height:600})
  await p.waitForTimeout(310)
  assert.ok(await dlg.evaluate(x=>x.getBoundingClientRect().right<=innerWidth+1))
  await close()
  assert.equal(await purpose.inputValue(),'После закрытия строки')
  assert.equal((await stat(1)).documentRequests,0)
  console.log('PASS ранняя отмена окна до и после размещения, немедленный переход, ввод не потерян')
})
