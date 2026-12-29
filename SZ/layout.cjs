const {firefox}=require('playwright-core')
const assert=require('node:assert/strict')
const host='http://localhost:'+Number(process.env.SZ_TEST_PORT||15576)
const frames=[
 [1920,1080],[1280,720],[1155,800],[651,770],[650,770],[601,770],[600,770],[480,770],[390,810],[320,720]
]
const expect=[
 ['due','amount','currency','payer','payer-for','recipient','inn','recipient-for','account','bank','clearing','bic','contract','basis','passport','vat','purpose'],
 ['due','amount','currency','payer','payer-for','recipient','inn','account','bank','recipient-for','second-account','second-bank','clearing','bic','contract','basis','request','passport','vat','purpose'],
 ['due','amount','currency','payer','payer-for','recipient','account','recipient-for','bank','second-account','second-bank','contract','basis','request','passport','purpose'],
 ['due','tax-kind','amount','payer','recipient','inn','kpp','oktmo','account','bank','clearing','bic','kbk','status','period','purpose'],
 ['due','payer','recipient','inn','kpp','oktmo','account','bank','clearing','bic','period','contributions','total','status','purpose']
]
;(async()=>{
 const b=await firefox.launch({headless:true})
 const ctx=await b.newContext({locale:'ru-RU',viewport:{width:1920,height:1080}})
 await ctx.route('**/*',r=>new URL(r.request().url()).origin===host?r.continue():r.abort())
 const p=await ctx.newPage()
 p.setDefaultTimeout(7500)
 const errors=[],results=[]
 p.on('pageerror',err=>errors.push(err.message.slice(0,180)))
 p.on('console',m=>{if(m.type()==='error')errors.push(m.text().slice(0,180))})
 const toggle=async (name,key,value)=>{
  await p.getByRole('button',{name,exact:true}).click()
  await p.locator('[data-clay-'+key+'-option="'+value+'"]').click()
  await p.waitForTimeout(300)
 }
 try{
 for(let i=1;i<=5;i++){
  await p.setViewportSize({width:1920,height:1080})
  await p.goto(host+'/sz'+i+'.aspx?id=0')
  await p.locator('[data-document-ready=yes]').waitFor()
  await p.waitForTimeout(300)
  const rows=await p.locator('.sz-fields :is([data-row],[data-section])').evaluateAll(nodes=>nodes.map(x=>x.dataset.row||x.dataset.section))
  assert.deepEqual(rows,expect[i-1])
  assert.equal(await p.locator('[aria-label="Справка и оформление"]').count(),1)
  assert.equal(await p.locator('.sz-fields .clay-grid').count(),0)
  assert.equal(await p.locator('.clay-document-heading .clay-document-actions a').count(),2)
  if(i===5)assert.deepEqual(await p.locator('[data-part]').evaluateAll(x=>x.map(e=>e.dataset.part)),['2','1','7','6','4'])
  if(i===3)assert.equal(await p.locator('[data-clay-field$="Swift"]').count(),2)
  for(const density of ['comfortable','compact','extra-compact']){
   await p.setViewportSize({width:1920,height:1080})
   await toggle('Плотность интерфейса','density',density)
   if(density==='compact')await toggle('Тема оформления','theme','classic:dark')
   if(density==='extra-compact')await toggle('Тема оформления','theme','classic:light')
   for(const [width,height] of frames){
    await p.setViewportSize({width,height})
    await p.waitForTimeout(110)
    const result=await p.evaluate(()=>{
     const q=s=>document.querySelector(s)
     const root=q('.sz-fields'),area=q('.clay-entity-form-content')
     const rect=e=>e.getBoundingClientRect()
     const visible=e=>e&&e.offsetWidth>0&&e.offsetHeight>0
     const overflow=[root,area,...root.querySelectorAll('.sz-group,.sz-row,.sz-line,.sz-parts,.clay-field-control')].filter(e=>e.scrollWidth-e.clientWidth>2)
     const clipped=[...root.querySelectorAll('.clay-field-label,.sz-group-title')].filter(e=>e.offsetWidth>2 && e.scrollWidth-e.clientWidth>1)
     const edges=[...root.querySelectorAll('input,textarea,button')].filter(e=>visible(e)&&(rect(e).left<0||rect(e).right>innerWidth+1))
     const lefts=[...document.querySelectorAll('.clay-document-header [data-clay-field=date],.sz-fields [data-row]:not([data-row$="-for"],[data-row="contributions"],[data-row="kpp"])')].map(e=>{
      const control=e.querySelector('.clay-field-control .clay-select-field,.clay-field-control .mud-input')
      return visible(control)?Math.round(rect(control).left):null
     }).filter(Number.isInteger)
     const date=q('[data-clay-field=Due] .mud-input')
     const bottom=rect(q('[data-clay-field=description]')).bottom
     const amount=q('[data-clay-field=Amount] .mud-input')
     return {density:document.documentElement.dataset.density,body:root.clientWidth,form:Math.round(rect(root).height),
      first:Math.round(rect(date).left),dateWidth:date.offsetWidth,amountWidth:amount.offsetWidth,available:area.clientHeight,
      height:date.offsetHeight,overflow:overflow.map(x=>x.className),clipped:clipped.map(x=>x.innerText),edges:edges.length,
      delta:Math.max(...lefts)-Math.min(...lefts),description:Math.round(bottom),lefts}
    })
    results.push({i,width,...result})
    if(result.overflow.length || result.clipped.length || result.edges || result.delta>2 || result.dateWidth<120 || result.amountWidth<80)
     console.log('REVIEW',i,width,JSON.stringify(result))
    if(process.argv[2] && density==='extra-compact' && [1920,390].includes(width)){
     await p.locator('.clay-entity-form-content').evaluate(el=>el.scrollTop=0)
     await p.screenshot({path:process.argv[2]+'/sz'+i+'-'+width+'.png'})
    }
   }
  }
  console.log('checked',i,results.length)
 }
 console.log('errors',errors)
 assert.equal(results.length,150)
 assert.equal(errors.length,0)
 for(const x of results){
  assert.deepEqual(x.overflow,[])
  assert.deepEqual(x.clipped,[])
  assert.equal(x.edges,0)
  assert.ok(x.delta<=2)
  assert.ok(x.dateWidth>=120 && x.amountWidth>=80)
 }
 }finally{
  if(process.argv[2])require('node:fs').writeFileSync(process.argv[2]+'/layout.json',JSON.stringify(results))
  await b.close()
 }
})().catch(err=>{console.error(err);process.exitCode=1})
