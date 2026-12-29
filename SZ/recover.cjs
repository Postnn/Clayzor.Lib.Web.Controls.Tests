// Только для отдельной сборки prepare.py с MemoryDocuments.
const {firefox}=require('playwright-core')
const assert=require('node:assert/strict')
const host='http://localhost:'+Number(process.env.SZ_TEST_PORT||15573)
;(async()=>{
 const b=await firefox.launch({headless:true})
 try{
 for(const run of ['early','late','before','after','protect','create-before','create-after','row-before','row-after']){
  const create=run.startsWith('create'),row=run.startsWith('row')
  const mode=run.split('-').at(-1)
  const ctx=await b.newContext({locale:'ru-RU'})
  await ctx.route('**/*',r=>new URL(r.request().url()).origin===host?r.continue():r.abort())
  const p=await ctx.newPage()
  const call=async name=>{
   const result=await ctx.request.post(host+'/_sz/'+name,{headers:{'X-SZ':'fixture'}})
   assert.ok(result.ok())
   return result.json()
  }
  const button=name=>p.getByRole('button',{name,exact:true}).first()
  p.setDefaultTimeout(5000)
  const retry=['before','after','protect'].includes(mode)
  const baseline=await call('start')
  await p.addInitScript(mode=>{
   const report=window.report={attempts:0,clears:0,failures:0,accepted:0,owners:[]}
   Object.defineProperty(window,'clayDraftStore',{configurable:true,set(store){
    Object.defineProperty(window,'clayDraftStore',{value:store,writable:true,configurable:true})
    const write=store.saveTypedScope,clear=store.replaceEditorScope,register=store.registerRam
    store.registerRam=function(...args){report.owners.push(args[5]);return register.apply(this,args)}
    store.replaceEditorScope=async function(...args){
     const result=await clear.apply(this,args)
     if(result && args[1]==='main' && args[3]===null && report.attempts)report.clears++
     return result
    }
    store.saveTypedScope=async function(...args){
     if(!JSON.parse(args[2]).PendingWrite)return write.apply(this,args)
     const n=++report.attempts
     if(n===1&&mode==='protect'||n===2&&mode==='before'){report.failures++;throw Error('delivery')}
     const result=await write.apply(this,args)
     report.accepted++
     if(n===2&&mode==='after'){report.failures++;throw Error('reply')}
     return result
    }
   }})
  },mode)
  const info=()=>p.evaluate(()=>({...window.report,owners:new Set(window.report.owners).size}))
  const ready=()=>p.locator('[data-document-ready=yes]').waitFor()
  try{
   await p.goto(host+'/test/sz?id='+(create?0:31))
   await ready()
   await call(retry?'unknown':'hold')
   if(create){
    const select=async(key,label)=>{
     await p.locator('[data-clay-field="'+key+'"] button').last().click()
     await p.locator('[role=listbox]:visible').getByRole('option',{name:label,exact:true}).first().click()
     await p.waitForTimeout(170)
    }
    const due=p.locator('[data-clay-field=Due] input:visible').first()
    await due.fill('02.01.2026')
    await due.press('Tab')
    await select('Валюта суммы','RUB')
    await select('Плательщик','Альфа')
    await select('Получатель','Бета')
    const account=p.locator('[data-clay-field="Банк и счёт получателя"] input')
    await p.waitForFunction(()=>document.querySelector('[data-clay-field="Банк и счёт получателя"] input')?.value==='0001')
    assert.equal(await account.inputValue(),'0001')
    assert.equal(await p.locator('[data-clay-field="BankBic"] input').inputValue(),'001')
    const amount=p.locator('[data-draft-key="Amount"]:visible').first()
    await amount.fill('120')
    await amount.press('Tab')
    await p.locator('.sz-fields textarea:visible').first().fill('Оплата')
   }
   if(row){
    const cell=p.locator('[data-clay-field*="/vat/"] input:visible').first()
    await cell.fill('105')
    await cell.press('Tab')
   }
   if(create||row){
    await p.waitForTimeout(350)
    await button('Применить').click()
   }else await p.getByRole('link',{name:'подписать',exact:true}).click()
   for(let tries=0;tries<50;tries++){
    if(retry?(await info()).failures===1:(await call('state')).waiting===1)break
    await p.waitForTimeout(100)
   }
   const first=await info()
   console.log(mode,first,await call('state'))
   assert.equal(first.failures,retry?1:0)
   if(mode==='protect'){
    assert.equal((await call('state')).signatureRequests,baseline.signatureRequests)
    console.log('PASS protect')
    continue
   }
   await button('Скрыть').click()
   await button('Вернуться').waitFor()
   if(mode==='early')await call('release')
   const count=mode==='before'?1:mode==='after'?2:0
   if(count)await call('read')
   await button('Вернуться').click()
   for(let n=0;n<count;n++){
    await button('Обновить').waitFor()
    if(n+1<count)await call('read')
    const previous=(await call('state')).reads
    await button('Обновить').click()
    for(let i=0;i<30 && (await call('state')).reads<=previous;i++)await p.waitForTimeout(80)
   }
   await ready()
   const restored=await info()
   assert.equal(restored.owners,1)
   assert.equal(restored.clears,retry?0:1)
   if(mode==='late'){assert.equal((await call('state')).waiting,1);await call('release')}
   if(retry){
    await p.locator('.clay-document-retained').waitFor()
    await button('Скрыть').click()
    await button('Вернуться').click()
    await ready()
    await p.locator('.clay-document-retained').waitFor()
    assert.equal((await info()).owners,1)
    assert.equal((await info()).clears,0)
    assert.ok(await button('Применить').isDisabled())
   }else assert.equal(await p.locator('.clay-document-history li').count(),1)
   const reads=(await call('state')).reads
   await button('Обновить').click()
   await p.waitForTimeout(440)
   const state=await call('state')
   assert.deepEqual([state.signatureRequests-baseline.signatureRequests,state.signWrites-baseline.signWrites,
    state.documentRequests-baseline.documentRequests,state.waiting],create||row?[0,0,1,0]:[1,1,0,0])
   assert.equal(state.numberCalls-baseline.numberCalls,create?1:0)
   assert.equal(state.coreWrites-baseline.coreWrites,create||row?1:0)
   if(row)assert.equal(state.sectionWrites-baseline.sectionWrites,2)
   if(!retry)assert.ok(state.reads>reads)
   console.log('PASS',run,JSON.stringify(restored),JSON.stringify(await info()),JSON.stringify(state))
  }catch(e){console.log((await p.locator('body').innerText()).slice(0,480));throw e}
  finally{await call('release');await ctx.close()}
 }
 }finally{await b.close()}
})().catch(e=>{console.error(e);process.exitCode=1})
