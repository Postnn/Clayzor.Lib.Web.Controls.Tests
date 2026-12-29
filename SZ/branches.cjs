const {firefox}=require('playwright-core')
const assert=require('node:assert/strict')
const host='http://localhost:'+Number(process.env.SZ_TEST_PORT||15573)
;(async()=>{
 const b=await firefox.launch({headless:true})
 const ctx=await b.newContext({locale:'ru-RU'})
 await ctx.route('**/*',r=>new URL(r.request().url()).origin===host?r.continue():r.abort())
 const p=await ctx.newPage()
 p.setDefaultTimeout(5200)
 p.on('console',m=>{if(m.type()==='error')console.log(m.text().slice(0,200))})
 p.on('dialog',d=>d.accept())
 const ready=async()=>{
  await p.locator('[data-document-ready=yes]').waitFor()
  await p.waitForFunction(()=>document.querySelector('[data-clay-edit-scope]') && !document.querySelector('.clay-document[aria-busy=true]'))
  await p.waitForTimeout(200)
 }
 const open=async(i,q)=>{await p.goto(host+'/sz'+i+'.aspx?'+q);await ready()}
 const btn=name=>p.getByRole('button',{name}).first()
 const check=async(i,id,name,part)=>{
  await open(i,'id='+id)
  const target=ctx.waitForEvent('page',{timeout:5500})
  await btn(name).click()
  const child=await target
  await child.waitForURL(/receiver/)
  const q=new URL(child.url()).searchParams
  assert.equal(q.get('docid'),String(id))
  assert.equal(q.get('part'),part)
  await child.close()
  await btn('Обновить связанные документы').click()
  console.log('PASS payment',i,id,part)
 }
 try{
  for(const i of [1,2,3,4,5]){
   await open(i,'id=0')
   assert.equal(await p.locator('[data-clay-field=number]').count(),0)
   await open(i,'id=32')
   assert.equal(await p.locator('[data-clay-field=number]').count(),1)
   await open(i,'id=31&readonly=yes&noSign=0&noSendMsg=yes')
   assert.ok(!await p.locator('.sz-fields textarea:visible').first().isEditable())
   assert.ok(await p.getByRole('link',{name:'подписать',exact:true}).isEnabled())
   for(const id of [33,34]){
    await p.goto(host+'/sz'+i+'.aspx?id='+id)
    await btn('Обновить').waitFor()
    assert.equal(await p.locator('.sz-fields').count(),0)
   }
   console.log('PASS access',i)
  }
  await p.goto(host+'/autosz.ashx?contractId=44&DocId=45')
  await ready()
  assert.equal(new URL(p.url()).pathname,'/sz1.aspx')
  await p.waitForFunction(()=>[...document.querySelectorAll('input')].some(x=>x.value==='Договор 44'))
  console.log('PASS auto')
  await open(4,'parentID=31')
  assert.equal(new URL(p.url()).searchParams.has('parentID'),false)
  assert.equal(await p.locator('.sz-fields textarea:visible').first().inputValue(),'Проверка')
  console.log('PASS copy')
  await open(1,'id=31&docId=44&fieldId=63')
  assert.equal(new URL(p.url()).searchParams.get('id'),'31')
  assert.equal(new URL(p.url()).searchParams.has('docId'),false)
  await p.waitForFunction(()=>[...document.querySelectorAll('input')].some(x=>x.value==='Договор 44'))
  await btn('Применить').click()
  await p.waitForTimeout(600)
  await p.reload()
  await ready()
  await p.waitForFunction(()=>[...document.querySelectorAll('input')].some(x=>x.value==='Договор 44'))
  const count=async()=>(await ctx.request.post(host+'/_sz/state',{headers:{'X-SZ':'fixture'}})).json()
  assert.equal((await count()).documentRequests,1)
  await p.goto(host+'/sz1.aspx?id=31&docId=44&fieldId=550')
  await btn('Обновить').waitFor()
  assert.equal(await p.locator('.sz-fields').count(),0)
  assert.equal((await count()).documentRequests,1)
  console.log('PASS triple')
  for(const i of [1,2,3,4])await check(i,35,i===3?'Создать SWIFT':'Создать поручение',null)
  await check(5,31,/Поручение · П.ф. 6/,'0')
  await check(5,36,/Поручение · ОПС/,'7')
 }catch(e){console.log(p.url(),(await p.locator('body').innerText()).slice(0,500));throw e}
 finally{await b.close()}
})().catch(err=>{console.error(err);process.exitCode=1})
