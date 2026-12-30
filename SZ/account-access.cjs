require('./scenario.js')(async({ctx,p,assert,field,button,ready,open,stat,invoke,purpose,edit})=>{
  const popup=async key=>{
    await p.locator('[data-clay-field="'+key+'"]').getByRole('button',{name:'Открыть список'}).click()
    const [child]=await Promise.all([ctx.waitForEvent('page'),button('Расширенный поиск').click()])
    await child.waitForURL(/receiver/)
    return child
  }
  const send=(child,id,n)=>child.evaluate(([id,n])=>new Promise((resolve,reject)=>{
    const requestId=new URLSearchParams(location.search).get('requestId')
    const timer=setTimeout(()=>reject(Error('Нет квитанции')),4600)
    window.addEventListener('message',function read(e){
      if(e.source!==window.opener||e.origin!==location.origin||e.data.type!=='clay-select-ack'||e.data.requestId!==requestId)return
      clearTimeout(timer)
      window.removeEventListener('message',read)
      resolve(e.data.decision)
    })
    window.opener.postMessage({type:'clay-select-return',requestId,receipt:'c'.repeat(32),revision:n,
       value:[{value:id,label:'Не доверять этому тексту'}]},location.origin)
  }),[id,n])
  await open(1,0)
  const child=await popup('Плательщик')
  await invoke('name-hold')
  const result=send(child,11,1).catch(e=>{
    if(child.isClosed() && !p.isClosed())return 'Closed'
    if(String(e.message).includes('квитанции'))return 'NotDelivered'
    throw e
  })
  for(let n=0;n<50&&(await stat(1)).held===0;n++)await p.waitForTimeout(70)
  assert.equal((await stat(1)).held,1)
  await invoke('employee-b')
  await invoke('resume')
  const decision=await result
  assert.notEqual(decision,'Accepted')
  await p.locator('.sz-fields').waitFor({state:'hidden'})
  assert.equal((await stat(1)).documentRequests,0)
  assert.equal(await p.locator('h1.clay-document-title,.clay-document-retained').count(),0)
  console.log('PASS смена сотрудника во время чтения выбора, отзыв доступа',decision)
  if(!child.isClosed())await child.close()
})
