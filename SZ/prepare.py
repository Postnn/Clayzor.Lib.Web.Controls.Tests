"""Build a separate web fixture with no production adapter, identity or connection strings."""
from datetime import date
from pathlib import Path
import tempfile, shutil, json, sys

port = int(sys.argv[1])
if not 1024 <= port <= 65535:
    raise ValueError("port")
config = sys.argv[2] if len(sys.argv)>2 else "Release"
drafts = "false" if "--no-drafts" in sys.argv[3:] else "true"
if config not in ("Debug","Release"):
    raise ValueError("configuration")
tests = Path(__file__).resolve().parents[1]
src = tests.parents[1] / "src"
name = "Kesco.App.Web.Docs.SZ"
source = src / name
target = Path(tempfile.mkdtemp(prefix="SZ-stand-"))
out = source / "bin" / "Fixture" / target.name
for glob in ("*.razor", "*.razor.css", "*.cs"):
    for path in source.glob(glob):
        shutil.copyfile(path, target / path.name)
shutil.copytree(source / "wwwroot", target / "wwwroot")
(target / "web.config").write_text("<configuration />", encoding="utf-8")
project = source / (name + ".csproj")
text = project.read_text(encoding="utf-8-sig").replace("$(ClaySrc)/", src.as_posix()+"/")
ref = tests / "bin" / config / "net10.0" / (tests.name+".dll")
assert ref.is_file()
text = text.replace("</Project>",f"""  <PropertyGroup><OutputPath>{out.as_posix()}/</OutputPath></PropertyGroup>
  <ItemGroup><Reference Include="{tests.name}"><HintPath>{ref.as_posix()}</HintPath></Reference></ItemGroup>
</Project>""")
(target / project.name).write_text(text, encoding="utf-8")
shutil.copyfile(Path(__file__).with_name("Recovery.razor.in"), target / "Recovery.razor")
(target / "appsettings.Development.json").write_text(json.dumps({"ClayDraft:Enabled":drafts, "URI_store_form":f"http://localhost:{port}/receiver",
    "URI_person_search":f"http://localhost:{port}/receiver","URI_person_form":f"http://localhost:{port}/receiver",
    "URI_store_search":f"http://localhost:{port}/receiver",
    "URI_budgetline_search":f"http://localhost:{port}/receiver",
    "SZ:ClearingExceptions:0":"28",
    "STP":{"Year":str(date.today().year),"RecipientId":"12","RecipientRSId":"13","RecipientBankId":"20","KBK":"999 0 00 00000 00 0000 010","Purpose":"ЕНП · проверка"},
    **{f"SZ:KBK{i}":f"999 0 00 00000 00 0000 {i:03d}" for i in range(1,13)}}), encoding="utf-8")
path = target / "Program.cs"
text = path.read_text(encoding="utf-8-sig")
text = text.replace('Environment.GetEnvironmentVariable("CLAYZOR_CONFIG")','(string?)null')
text = text.replace("di.AddAuthentication(NegotiateDefaults.AuthenticationScheme).AddNegotiate();","")
text = text[:text.index("foreach (var source")] + text[text.index("di.AddScoped<Launch>()"):]
text = text.replace("var app=builder.Build();",f"""
builder.WebHost.UseUrls("http://localhost:{port}");
Clayzor.Lib.Web.Controls.Tests.SZ.WebStand.Register(builder);
var app=builder.Build();
Clayzor.Lib.Web.Controls.Tests.SZ.WebStand.Attach(app);""")
assert "DbManager" not in text and "Negotiate()" not in text
if "--windows" in sys.argv[3:]:
    # Оставляем синтетические данные и подключаем Windows только к этому временному хосту.
    text = text.replace('var app=builder.Build();', """
di.AddAuthentication(NegotiateDefaults.AuthenticationScheme).AddNegotiate();
di.PostConfigure<Microsoft.AspNetCore.Authentication.AuthenticationOptions>(options =>
{
    options.DefaultAuthenticateScheme = NegotiateDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = NegotiateDefaults.AuthenticationScheme;
});
var app=builder.Build();""")
if "--base" in sys.argv[3:]:
    text = text.replace('app.UseClayStaticFiles();','app.UsePathBase("/memos");\napp.UseClayStaticFiles();')
path.write_text(text, encoding="utf-8")
print(json.dumps(dict(project=str(target/project.name), directory=str(target), exe=str(out/"net10.0"/(name+".exe")))))
