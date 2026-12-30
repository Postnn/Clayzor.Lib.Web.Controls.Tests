import {test} from 'node:test'
import assert from 'node:assert/strict'
import {readFileSync} from 'node:fs'
import {runInNewContext} from 'node:vm'

const src=path=>readFileSync(new URL('../../../src/'+path,import.meta.url),'utf8')
const parent=src('Kesco.App.Web.Docs.SZ/wwwroot/js/sz-editor.js')
const receiver=src('Kesco.App.Web.Docs.Payments/wwwroot/js/payment.js')
const sender='http://localhost:5030'
const target='http://localhost:5032'
const attempt='1'.repeat(32)
const delivery='2'.repeat(32)
const flush=()=>new Promise(resolve=>setImmediate(resolve))

function stand() {
    const replies=[],reads=[],listeners=new Map()
    const children=[]
    let acknowledge=true
    const win={
        addEventListener:(name,fn)=>listeners.set(name,fn),
        removeEventListener:name=>listeners.delete(name),
        clayFormWindow:{
            openHandle(url,key,defaults,name,registration){
                const child={url,key,name,registration,closed:false,postMessage:(data,origin)=>replies.push({data,origin})}
                children.push(child)
                return child
            },
            async refreshOpenedChild(child,id){
                assert.equal(child.registration,id)
                reads.push(id)
                return acknowledge
            }
        }
    }
    runInNewContext(parent,{window:win,document:{baseURI:sender+'/'},location:{origin:sender},URL,
        setInterval:()=>1,clearInterval(){},MutationObserver:class {observe(){}}})
    const open=(token=attempt,key='first')=>{
        assert.equal(win.clayDocumentChild.open(target+'/f2066.aspx?docid=8',key,'private',token,target),true)
        return children.at(-1)
    }
    const emit=(source,origin=target,token=attempt,tag=delivery)=>listeners.get('message')?.({
        source,origin,data:{kind:'clay.document.changed',attempt:token,delivery:tag}
    })
    return {open,emit,reads,replies,win,set ok(value){acknowledge=value}}
}

test('Владелец проверяет origin, попытку, окно и повтор запроса ACK',async()=>{
    const s=stand(),child=s.open()
    assert.equal(child.url.includes('private'),false)
    s.emit({},target)
    s.emit(child,sender)
    s.emit(child,target,'3'.repeat(32))
    await flush()
    assert.equal(s.reads.length,0)
    s.ok=false
    s.emit(child)
    await flush()
    assert.equal(s.reads.length,1)
    assert.equal(s.replies.length,0)
    s.ok=true
    s.emit(child)
    s.emit(child)
    await flush()
    s.emit(child)
    await flush()
    assert.equal(s.reads.length,2)
    assert.equal(s.replies.length,2)
    assert.ok(s.replies.every(x=>x.origin===target && x.data.delivery===delivery))
    s.emit(child,target,attempt,'4'.repeat(32))
    await flush()
    assert.equal(s.reads.length,3)
})

test('Открытие новой попытки не отменяет другую часть. Закрытый владелец не отвечает',async()=>{
    const s=stand(),first=s.open(),other=s.open(attempt,'part7'),last=s.open('a'.repeat(32))
    assert.notEqual(first.name,last.name)
    s.emit(first)
    s.emit(other)
    s.emit(last,target,'a'.repeat(32))
    await flush()
    assert.equal(s.reads.length,2)
    s.win.clayDocumentChild.dispose('private')
    s.emit(last,target,'a'.repeat(32),'5'.repeat(32))
    await flush()
    assert.equal(s.reads.length,2)
})

test('Окно платежа не принимает чужой ACK, при потере ответа повторяет только уведомление',async()=>{
    let listener,retry
    const sent=[]
    const opener={closed:false,postMessage:(data,origin)=>sent.push({data,origin})}
    const win={opener}
    runInNewContext(receiver,{window:win,document:{},MutationObserver:class {observe(){}},URL,opener,location:{href:target+'/f2066.aspx?_docAttempt='+attempt},
        addEventListener:(name,fn)=>{listener=fn},removeEventListener:()=>{listener=null},
        setInterval:fn=>{retry=fn;return 1},clearInterval(){}})
    const result=win.paymentSaved(sender,delivery)
    const data={kind:'clay.document.read',attempt,delivery}
    listener({origin:target,source:opener,data})
    listener({origin:sender,source:{},data})
    listener({origin:sender,source:opener,data:{...data,attempt:'other'}})
    retry()
    assert.equal(sent.length,2)
    assert.ok(sent.every(x=>x.origin===sender && x.data.delivery===delivery))
    listener({origin:sender,source:opener,data})
    assert.equal(await result,true)
    assert.equal(listener,null)
    opener.closed=true
    assert.equal(await win.paymentSaved(sender,delivery),false)
})
