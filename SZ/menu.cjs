require('./scenario.js')(async ({assert,ctx,p,field,button,choose,ready,open,stat,invoke,reload})=>{
  const create=button('Создать поручение')
  const refresh=button('Обновить связанные документы')
  const external=async click=>{
   const popup=ctx.waitForEvent('page',{timeout:6000})
   await click()
   const child=await popup
   await child.waitForURL(/receiver/)
   return child
  }
  const params=target=>new URL(target.url()).searchParams
  for(const mode of [11,21,12,22]){
    const single=mode%10===1
    await invoke((single?'single-':'multiple-')+mode)
    await open(1,35)
    await create.waitFor()
    if(single){
      await invoke('child')
      await create.click()
      await p.getByText('Документ или условия перехода изменились. Обновите список.').waitFor()
      assert.equal(ctx.pages().length,1)
      await refresh.click()
      await p.getByText('Платёж 79',{exact:true}).first().waitFor()
      assert.equal(await create.count(),0)
      await invoke('single-'+mode)
      await refresh.click()
      await create.waitFor()
    }
    const child=await external(()=>create.click())
    const query=params(child)
    assert.equal(query.get('docid'),'35')
    assert.equal(query.get('source'),'test')
    assert.equal(query.get('fieldId'),single?'50':null)
    assert.ok(query.has('_clayParentRefresh'))
    assert.equal(await child.evaluate(()=>opener.clayFormWindow.refreshOpenedChild(window,'unrelated')),false)
    await child.close()
    if(!single){
      const other=await external(()=>choose('Связать существующий документ','Платёж 79'))
      const accepted=params(other)
      assert.equal(accepted.get('docid'),'35')
      assert.equal(accepted.get('fieldId'),'50')
      assert.equal(accepted.get('Id'),'79')
      await invoke('child')
      await invoke('probe-fail')
      assert.equal(await other.evaluate(()=>opener.clayFormWindow.refreshOpenedChild(window,new URL(location.href).searchParams.get('_clayParentRefresh'))),false)
      await p.getByText('Платёж 79',{exact:true}).first().waitFor({state:'hidden'})
      assert.equal(await other.evaluate(()=>opener.clayFormWindow.refreshOpenedChild(window,new URL(location.href).searchParams.get('_clayParentRefresh'))),true)
      await p.getByText('Платёж 79',{exact:true}).first().waitFor()
      await other.close()
    }
    assert.equal((await stat(1)).documentRequests,0)
    console.log('PASS режим связей',mode)
  }
})
