// Реальные скрипты обеих форм, без открытия окна и доступа к сети.
const assert=require("node:assert/strict");
const fs=require("node:fs"),vm=require("node:vm"),path=require("node:path");
const run=(file,env)=>vm.runInNewContext(fs.readFileSync(path.resolve(__dirname,"../../src",file),"utf8"),env);
async function test(){
  const address="http://localhost/Resource.aspx?return=1&id=71";
  const win={opener:{focus(){}},location:new URL(address),close(){this.closed=true}};
  let url=address, refreshes=0;
  win.opener.clayFormWindow={refreshOpenedChild:async()=>{refreshes++;return true}};
  const env={window:win,location:win.location,history:{replaceState(s,t,u){url=u.toString()}},URL,URLSearchParams,escape,console};
  run("Kesco.App.Web.Resources/wwwroot/resourceCard.js",env);
  assert.equal(await win.resourceCard.notifyTree(""),true);
  assert.equal(win.returnValue,undefined);
  assert.equal(await win.resourceCard.notifyTree("key"),true);
  assert.equal(refreshes,1);
  assert.equal(url,address);
  win.close();assert.equal(win.returnValue,undefined);
  win.closed=false;
  win.resourceCard.returnLegacy(71,false);
  assert.equal(win.returnValue,71);
  win.closed=false;
  let attempt=0;
  env.document={createElement:()=>({appendChild(){}})};
  env.FormData=class extends URLSearchParams{};
  env.fetch=async (address,options)=>{
    assert.equal(options.headers["X-Clay-Confirm"],"1");
    if(++attempt===1)throw Error("lost ACK");
    return {ok:true,redirected:false};
  };
  run("Clayzor.Lib.Web.Controls/wwwroot/js/clayFormWindow.js",env);
  const finish=()=>win.clayDialogResult.finish("http://localhost/DialogResult.ashx","field","key",false,[{value:"1"}]);
  assert.equal(await finish(),false);assert.equal(win.closed,false);
  assert.equal(await finish(),true);assert.equal(win.closed,true);
  console.log("R03/R04 OK");
}
test().catch(error=>{console.error(error);process.exitCode=1});
