const vm=require('node:vm'),fs=require('node:fs'),assert=require('node:assert/strict');
const code=fs.readFileSync(process.argv[2],'utf8');
function open(){
 const posts=[],cookies=[];
 const document={referrer:'https://test.invalid/p',body:{append(){}},set cookie(x){cookies.push(x)},
 createElement(){return {fields:{},append(i){this.fields[i.name]=i.value},submit(){posts.push(this.fields)}}}};
 const window={opener:{closed:false},close(){}};
 vm.runInNewContext(code,{document,window,URL,location:{origin:'https://test.invalid'}});
 return {posts,cookies,window,send:window.storesWindow.send};
}
let a=open(),b=open();
a.window.opener.closed=true;
assert.equal(a.send(null,2),false);
assert.equal(b.posts.length,0);
const label="Банк 'А'";
assert(b.send('/callback',71,label,'field','1'));
assert(!b.send('/callback',72,'other'));
assert.equal(b.posts.length,1);
assert.deepEqual(JSON.parse(unescape(b.posts[0].value)),[{value:71,label}]);
assert.equal(b.posts[0].control,'field');
assert.equal(b.posts[0].escaped,'1');
assert.equal(b.posts[0].multiReturn,'1');
const c=open();
assert(c.send(null,71));assert.equal(c.window.returnValue,71);
assert.deepEqual(c.cookies.map(s=>s.split(';')[0]),['DlgRez=1','RetVal=71','ParentAction=0']);
console.log('MVC V4 closed opener OK');
