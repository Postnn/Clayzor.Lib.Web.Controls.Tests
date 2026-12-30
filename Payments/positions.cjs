// Чтение сохранённой ЭФ с двумя позициями. PY176_POSITION = тип,документ,секция,ключ второй строки.
// В окне отправителя работает штатный claySelectAdvancedSearch с проверочным обработчиком ApplyAsync.
const {firefox}=require('playwright-core')
const assert=require('node:assert/strict')
const origin='http://localhost:5032',sender='http://localhost:5030'
const [kind,documentId,section,positionId]=(process.env.PY176_POSITION||'').split(',')
assert.ok(['2066','2259','2339'].includes(kind)&&['vat','budget'].includes(section)&&
 [documentId,positionId].every(v=>/^[1-9]\d*$/.test(v))&&documentId!==positionId,'Нужна вторая сохранённая позиция тестового документа')
const url=origin+'/f'+kind+'.aspx?Id='+documentId+'&readonly=yes'
;(async()=>{
 const b=await firefox.launch({headless:true,firefoxUserPrefs:{
  'network.negotiate-auth.trusted-uris':origin+','+sender,'network.automatic-ntlm-auth.trusted-uris':origin+','+sender,
  'network.negotiate-auth.delegation-uris':'','network.proxy.type':0,
  'network.websocket.enabled':false,'signon.rememberSignons':false
 }})
 try{
  const c=await b.newContext({locale:'ru-RU',viewport:{width:1366,height:768}})
  await c.routeWebSocket('**/*',ws=>ws.close())
  await c.route('**/*',r=>[origin,sender].includes(new URL(r.request().url()).origin)?r.continue():r.abort())
  const owner=await c.newPage()
  owner.setDefaultTimeout(15500)
  const pick=q=>q.locator('[data-section="'+section+'"] tbody tr').nth(1).getByRole('button',{name:'Выбрать',exact:true})
  const press=async(q,key)=>{
   await q.locator('[data-document-ready=yes] .payment').waitFor()
   await pick(q).waitFor()
   await q.waitForFunction(section=>{
    const row=document.querySelectorAll('[data-section="'+section+'"] tbody tr')[1]
    return [...row.querySelectorAll('button')].some(x=>x.textContent.trim()==='Выбрать'&&!x.disabled)
   },section)
   await pick(q).press(key)
  }
  await owner.goto(sender+'/sz1.aspx')
  await owner.locator('[data-document-ready=yes]').waitFor()
  for(const key of ['Enter','Space']){
   for(const items of [true,false]){
    const popup=owner.waitForEvent('popup')
    const request=await owner.evaluate(({url,items})=>{
     window.answers=[]
     const id=crypto.randomUUID().replaceAll('-','')
     window.claySelectAdvancedSearch.open(url+(items?'&returnFormat=items':''),id,{
      invokeMethodAsync:async(name,token,revision,value)=>{
       if(name==='ApplyAsync')window.answers.push({token,revision,value})
       return 'Accepted'
      }
     },false,true)
     return id
    },{url,items})
    const q=await popup
    q.setDefaultTimeout(14000)
    const closed=q.waitForEvent('close',{timeout:22500})
    await press(q,key)
    await closed
    const answers=await owner.evaluate(()=>window.answers)
    assert.equal(answers.length,1)
    assert.equal(answers[0].token,request)
    assert.equal(answers[0].revision,1)
    if(items){
     assert.equal(answers[0].value.length,1)
     const [item]=answers[0].value
     assert.equal(item.value,Number(positionId))
     assert.ok(item.label.includes(' · ')&&!item.label.startsWith('№'))
    } else assert.equal(answers[0].value,Number(positionId))
    console.log(key,items?'items':'ключ','принято один раз')
   }
  }
  const retryPopup=owner.waitForEvent('popup')
  await owner.evaluate(address=>{
   window.answers=[]
   window.claySelectAdvancedSearch.open(address,crypto.randomUUID().replaceAll('-',''),{
    invokeMethodAsync:async(name,token,revision,value)=>{
     if(name!=='ApplyAsync')return
     window.answers.push({revision,id:value[0].value})
     return window.answers.length===1?'Rejected':'Accepted'
    }
   },false,true)
  },url+'&returnFormat=items')
  const retry=await retryPopup
  await retry.locator('[data-document-ready=yes] .payment').waitFor()
  await retry.locator('[data-section="'+section+'"] tbody tr').first().getByRole('button',{name:'Выбрать',exact:true}).press('Enter')
  await retry.getByText('Получатель отклонил позицию.',{exact:false}).first().waitFor()
  const accepted=retry.waitForEvent('close',{timeout:15000})
  await press(retry,'Space')
  await accepted
  const answers=await owner.evaluate(()=>window.answers)
  assert.deepEqual(answers.map(x=>x.revision),[1,2])
  assert.notEqual(answers[0].id,answers[1].id)
  assert.equal(answers[1].id,Number(positionId))
  console.log('После отказа принята вторая позиция')
  await owner.goto(origin+'/')
  await owner.waitForFunction(()=>window.clayFormWindow?.openHandle instanceof Function)
  const raw=async extra=>{
   const popup=owner.waitForEvent('popup')
   await owner.evaluate(address=>{
    window.results=[]
    window.child=window.clayFormWindow.openHandle(address,'payment-test',{width:1120,height:800,resizable:true},'_blank')
   },url+'&return=1'+extra)
   const q=await popup
   q.setDefaultTimeout(13500)
   await pick(q).waitFor()
   await owner.evaluate(()=>{
    const w=window.child
    w.addEventListener('pagehide',()=>window.results.push(w.returnValue),{once:true})
   })
   return q
  }
  const legacy=await raw('')
  const closed=legacy.waitForEvent('close',{timeout:18000})
  await press(legacy,'Space')
  await closed
  assert.deepEqual(await owner.evaluate(()=>window.results),[Number(positionId)])
  const wrong=await raw('&requestId=&returnOrigin=')
  await press(wrong,'Enter')
  await wrong.getByText('Не удалось вернуть выбранную позицию.',{exact:false}).first().waitFor()
  assert.deepEqual(await owner.evaluate(()=>window.results),[])
  await wrong.close()
  const printed=await c.newPage()
  assert.equal((await printed.goto(url+'&return=1&prn=yes')).status(),200)
  assert.equal(await printed.getByText('Выбрать',{exact:true}).count(),0)
  assert.ok(await printed.locator('img.barcode').count())
  const other=url.replace('/f'+kind+'.aspx',kind==='2066'?'/f2259.aspx':'/f2066.aspx')
  const denied=await printed.goto(other+'&prn=yes')
  assert.equal(denied.status(),400)
  assert.equal(await printed.locator('img.barcode').count(),0)
  assert.equal((await printed.locator('body').innerText()).trim(),'Электронная форма недоступна.')
  console.log('Старое окно, пустые параметры и печать проверены')
 }finally{await b.close()}
})().catch(e=>{console.error(e.message.slice(0,320));process.exitCode=1})
