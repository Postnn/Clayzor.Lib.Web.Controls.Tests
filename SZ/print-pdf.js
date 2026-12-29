// Дополнительная проверка физического разбиения. Параметры передаются только процессу теста.
const {chromium}=require('playwright-core')
const assert=require('node:assert/strict')
const {mkdtempSync,writeFileSync,unlinkSync,rmdirSync}=require('node:fs')
const {tmpdir}=require('node:os')
const {join}=require('node:path')
const {execFileSync}=require('node:child_process')
const host='http://localhost:'+Number(process.env.SZ_TEST_PORT||15573)
;(async()=>{
  const textTool=process.env.SZ_PDF_TEXT
  assert.ok(textTool&&process.env.SZ_PDF_BROWSER,'Задайте SZ_PDF_TEXT и SZ_PDF_BROWSER')
  const browser=await chromium.launch({executablePath:process.env.SZ_PDF_BROWSER,headless:true})
  const folder=mkdtempSync(join(tmpdir(),'sz-print-'))
  try{
    const c=await browser.newContext({locale:'ru-RU',viewport:{width:1280,height:720}})
    await c.route('**/*',r=>new URL(r.request().url()).origin===host?r.continue():r.abort())
    const p=await c.newPage()
    p.setDefaultTimeout(7500)
    await p.emulateMedia({media:'print'})
    console.log('Chrome',browser.version())
    for(const [n,approval] of [[1],[2],[3],[4],[5],[1,true],[2,true],[3,true]]){
      const path=approval?'/V/sz'+n+'p1.aspx?id=61':'/sz'+n+'.aspx?id=61&prn=yes&msg=yes'
      const res=await p.goto(host+path)
      assert.equal(res.status(),200)
      assert.match(res.headers()['cache-control'],/no-store/)
      assert.match(res.headers()['content-security-policy'],/script-src 'none'/)
      assert.ok(await p.locator('main').evaluate(el=>el.clientWidth>=640&&el.clientWidth<=655&&el.scrollWidth<=el.clientWidth+1))
      const pdf=await p.pdf({format:'A4',preferCSSPageSize:true,printBackground:true})
      const file=join(folder,n+'.pdf')
      writeFileSync(file,pdf)
      let content
      try{
        content=execFileSync(textTool,['-enc','UTF-8','-layout',file,'-'],{encoding:'utf8',windowsHide:true})
      }finally{unlinkSync(file)}
      const pages=content.split('\f').filter(x=>x.trim())
      const text=content.replace(/\s/g,'')
      assert.ok(pages.length>=2)
      assert.equal(text.includes('Я'.repeat(207)+'ЮЭЁ'),!approval)
      assert.equal(text.includes('Дляподписиутверждающего'),!!approval)
      assert.ok(text.includes('А'.repeat(530)))
      assert.equal((text.match(/Подписант/g)||[]).length,20)
      assert.ok(text.includes('Конецописания'))
      assert.equal(text.includes('Сообщения'),!approval)
      if(n<=3)assert.match(text,/Поставка.*54[.,]00.*Таможенноеоформление.*66[.,]00.*Итого120/)
      console.log('PASS A4',n,approval?'утверждение':'стандарт','pages',pages.length,'без потери текста')
    }
  }finally{await browser.close();rmdirSync(folder)}
})().catch(err=>{console.error(err);process.exitCode=1})
