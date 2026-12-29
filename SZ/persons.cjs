// Модель окна-справочника. Возврат обрабатывается настоящими ClaySelect и формой.
const {firefox}=require('playwright-core')
const assert=require('node:assert/strict')
const host='http://localhost:'+Number(process.env.SZ_TEST_PORT||15573)
;(async()=>{
 const b=await firefox.launch({headless:true})
 const ctx=await b.newContext({locale:'ru-RU'})
 await ctx.route('**/*',r=>new URL(r.request().url()).origin===host?r.continue():r.abort())
 const p=await ctx.newPage()
 p.setDefaultTimeout(5600)
 const open=async key=>{
  const field=p.locator('[data-clay-field="'+key+'"]')
  await field.getByRole('button',{name:'Открыть список'}).click()
  const options=p.getByRole('option')
  await options.nth(1).hover()
  assert.ok(await options.evaluateAll(nodes=>{
    const a=nodes[0],h=nodes[1]
    return a.classList.contains('clay-select-option--active') && h.matches(':hover') &&
           getComputedStyle(a).color===getComputedStyle(a.parentNode).color &&
           getComputedStyle(a).backgroundColor!==getComputedStyle(h).backgroundColor
  }))
  const shown=ctx.waitForEvent('page',{timeout:6500})
  await p.getByRole('button',{name:'Расширенный поиск'}).click()
  const child=await shown
  await child.waitForURL(/receiver/)
  const params=new URL(child.url()).searchParams
  for(const [k,v] of Object.entries({return:'1',returnFormat:'items',returnAck:'1',returnOrigin:host,clid:key==='Плательщик'?'28':'29'}))assert.equal(params.get(k),v,k)
  assert.match(params.get('PersonValidAt'),/^\d{8}$/)
  assert.equal(params.get('PersonAllBProject'),key==='Плательщик'?'1':null)
  return child
 }
 const send=(child,id,n)=>child.evaluate(([id,n])=>new Promise((resolve,reject)=>{
  const requestId=new URLSearchParams(location.search).get('requestId')
  const timer=setTimeout(()=>reject(Error("Нет квитанции")),4500)
  window.addEventListener('message',function read(e){
   if(e.source!==window.opener||e.origin!==location.origin||e.data.type!=='clay-select-ack'||e.data.requestId!==requestId)return
   clearTimeout(timer);window.removeEventListener('message',read);resolve(e.data.decision)
  })
  window.opener.postMessage({type:'clay-select-return',requestId,receipt:'d'.repeat(32),revision:n,
    value:[{value:id,label:'Подменённый текст'}]},location.origin)
 }),[id,n])
 try{
  await p.goto(host+'/master.aspx')
  const first=await open('Плательщик')
  assert.equal(await send(first,999,1),'Rejected')
  assert.equal(await send(first,11,2),'Accepted')
  assert.equal(await send(first,11,2),'Accepted')
  await first.close()
  await p.waitForTimeout(500)
  assert.equal(await p.getByRole('combobox').inputValue(),'Альфа')
  const view=ctx.waitForEvent('page')
  await p.getByRole('button',{name:'Просмотреть сущность'}).click()
  const card=await view
  await card.waitForURL(/receiver/)
  assert.equal(new URL(card.url()).searchParams.get('id'),'11')
  await card.close()
  await p.getByRole('button',{name:'Далее',exact:true}).click()
  await p.getByText('Коммерческий платёж',{exact:true}).click()
  await p.getByRole('button',{name:'Далее',exact:true}).click()
  const second=await open('Получатель')
  await second.close()
  await p.waitForTimeout(550)
  assert.equal(await p.getByRole('combobox').inputValue(),'')
  console.log('PASS Persons filters, duplicate ACK, dossier, cancel, hover')
 }catch(e){console.log((await p.locator('body').innerText()).slice(0,250));throw e}
 finally{await b.close()}
})().catch(err=>{console.error(err);process.exitCode=1})
