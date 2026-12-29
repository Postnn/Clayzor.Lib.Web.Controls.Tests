"""Изолированная сборка для ручного или браузерного испытания. Только исходники проверяемой копии."""
from pathlib import Path
import argparse
import json
import re
import shutil
import sys
import tempfile

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--port", type=int, default=5029)
parser.add_argument("--no-drafts", action="store_true")
args = parser.parse_args()
if not 1024 <= args.port <= 65535:
    parser.error("Нужен свободный локальный порт от 1024 до 65535")
tests = Path(__file__).resolve().parents[2]
project = "Kesco.App.Web.Docs.Vacation"
source = tests.parents[1] / "src" / project
host = Path(tempfile.mkdtemp(prefix="Vacation-stand-"))
out = source / "bin" / "Fixture" / host.name
reference = tests / "bin/Release/net10.0" / (tests.name + ".dll")
if not reference.is_file():
    sys.exit("Сначала соберите профильные тесты в Release")
shutil.copyfile(source.parents[1] / "Directory.Build.targets", host / "Directory.Build.targets")
for name in ("_Imports.razor", "appsettings.json"):
    shutil.copyfile(source / name, host / name)
for name in ("Components", "Services"):
    shutil.copytree(source / name, host / name)

example = tests / "Documents/Example"
for folder in (Path(__file__).parent, example):
    for template in folder.glob("*.razor.in"):
        shutil.copyfile(template,host / "Components/Pages" / template.stem)

def adjust(value, old, new):
    assert value.count(old) == 1, old
    return value.replace(old, new)

csproj = (source / (project + ".csproj")).read_text(encoding="utf-8-sig")
csproj = re.sub(r'<ProjectReference Include="([^"]+)"',lambda m:
    f'<ProjectReference Include="{(source / m.group(1)).resolve().as_posix()}"',csproj)
csproj = adjust(csproj, "</Project>", f"""
  <PropertyGroup>
    <OutputPath>{out.as_posix()}/</OutputPath>
    <VersionSuffix>fixture</VersionSuffix>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="Kesco.App.Web.Users">
      <HintPath>{(reference.parent / 'Kesco.App.Web.Users.dll').as_posix()}</HintPath>
    </Reference>
    <Reference Include="{tests.name}">
      <HintPath>{reference.as_posix()}</HintPath>
      <Private>true</Private>
    </Reference>
  </ItemGroup>
</Project>""")
(host / (project + ".csproj")).write_text(csproj, encoding="utf-8")

# Дополнительный адрес тестового родителя использует тот же статический ответ заявления.
printing = host / "Services" / "VacationPrint.cs"
printing.write_text(adjust(printing.read_text(encoding="utf-8-sig"), '["/","/Holiday.aspx"]',
                           '["/","/Holiday.aspx","/test/recover"]'), encoding="utf-8")

program = (source / "Program.cs").read_text(encoding="utf-8-sig")
program = adjust(program,'var configDirectory = Environment.GetEnvironmentVariable("CLAYZOR_CONFIG");',
    'string? configDirectory = null;')
program = adjust(program,"services.AddAuthentication(NegotiateDefaults.AuthenticationScheme).AddNegotiate();","")
start = program.index("services.AddInventoryThemePreferences(")
program = program[:start] + program[program.index("services.AddRazorComponents()", start):]
start = program.index("foreach (var key in")
program = program[:start] + program[program.index("services.AddClayEntityPresence();", start):]
program = adjust(program,"services.AddScoped<IDocumentMessages,SqlDocumentMessages>();","")
start = program.index("services.AddScoped<IDocumentActor")
program = program[:start] + program[program.index("services.AddScoped<VacationEditors>();", start):]
program = adjust(program,"var app = builder.Build();", f"""
builder.WebHost.UseUrls("http://localhost:{args.port}");
Clayzor.Lib.Web.Controls.Tests.Vacation.VacationWebStand.Register(builder);
var app = builder.Build();
Clayzor.Lib.Web.Controls.Tests.Vacation.VacationWebStand.Attach(app);
""")
if (example / "TestWorkOrder.razor.in").is_file():
    program = adjust(program, "var app = builder.Build();",
        "Clayzor.Lib.Web.Controls.Tests.Documents.Example.WorkOrderWebStand.Register(services);\nvar app = builder.Build();")
    program = adjust(program, "app.UseVacationPrint();",
        "app.UseVacationPrint();\nClayzor.Lib.Web.Controls.Tests.Documents.Example.WorkOrderWebStand.Attach(app);")
(host / "Program.cs").write_text(program, encoding="utf-8")
cfg = {key:f"http://localhost:{args.port}/test/{route}" for key, route in [
    ("URI_user_search","users/search"), ("URI_user_form","users/user"),
    ("URI_person_search","persons/Search"), ("URI_person_form","persons/Dossier.aspx"),
    ("URI_wiki_help","help")]}
cfg["ClayDraft:Enabled"] = "false" if args.no_drafts else "true"
(host / "appsettings.Development.json").write_text(json.dumps(cfg), encoding="utf-8")
print(json.dumps({"port":args.port, "project":str(host / (project+".csproj")), "dir":str(host),
                  "exe":str(out / "net10.0" / (project+".exe"))}))
