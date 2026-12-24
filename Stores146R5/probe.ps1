# Одни и те же вставки в изолированную копию теста до и после синхронизации.
# Вход — корень подготовленного суперпроекта, путь к новому временному каталогу.
param([Parameter(Mandatory)][string]$Out)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../../..").Path
$tests=Join-Path $root 'tests/Clayzor.Lib.Web.Controls.Tests'
New-Item -ItemType Directory -Path $Out|Out-Null
$project='Clayzor.Lib.Web.Controls.Tests.csproj'
$xml=[IO.File]::ReadAllText("$tests/$project").Replace('..\..\src\',"$root\src\")
[IO.File]::WriteAllText("$Out/$project",$xml)
Copy-Item "$root/Directory.Build.targets" $Out
# Только файлы стенда. То же имя сборки требуется для тестового подключения DALC.
Copy-Item "$tests/ClayGridTestDbFakes.cs" $Out
$nav=Get-Content "$tests/ClayGridReinitTests.cs" -Raw
$begin=$nav.IndexOf('internal sealed class FakeNavigationManager')
$end=$nav.IndexOf("`n}",$begin)
if($begin -lt 0 -or $end -lt 0){throw 'FakeNavigationManager'}
Copy-Item "$tests/Stores146/Store146Screen.cs" $Out
$navCode='using Microsoft.AspNetCore.Components; namespace Clayzor.Lib.Web.Controls.Tests; '+$nav.Substring($begin,$end-$begin+2)
[IO.File]::WriteAllText("$Out/FakeNavigationManager.cs",$navCode)
$factory=Get-Content "$tests/ClayTreeMutationAbortTests.cs" -Raw
$factory=[regex]::Match($factory,'(?ms)^internal static class SqlExceptionFactory.*?^}').Value
if (!$factory){throw 'SqlExceptionFactory'}
[IO.File]::WriteAllText("$Out/SqlExceptionFactory.cs",'using Microsoft.Data.SqlClient; using System.Reflection; namespace Clayzor.Lib.Web.Controls.Tests; '+$factory)
$body=[IO.File]::ReadAllText("$tests/Store150RecoveryTests.cs")
$i=$body.IndexOf('    [Theory,InlineData("data")')
$j=$body.IndexOf('        var late=', $i)
$k=$body.IndexOf('        var read=view.Page.', $j)
if($i -lt 0 -or $j -lt $i -or $k -lt $j){throw 'Pending'}
$prefix=$body.Substring(0,$i)+'    [Theory]'+[Environment]::NewLine
foreach($name in 'data','error','cancel','current'){
    foreach($number in 1,5,6){
        $prefix+=('    [InlineData("{0}",{1})]' -f $name,$number)+[Environment]::NewLine
    }
}
$prefix+='    public async Task Pending(string outcome,int hold)'+[Environment]::NewLine+'    {'+[Environment]::NewLine
$probe=Get-Content "$PSScriptRoot/Probe.cs.txt" -Raw
$setup=$body.Substring($j,$k-$j)
$first=$setup.LastIndexOf('        ', $setup.LastIndexOf('view.'))
$actions=$body.Substring($j+$first)
$actions=$actions.Substring(0,$actions.LastIndexOf('    }'))
$setup=$setup.Substring(0,$first).Replace('Rows(151,1,50)','Gate(1,Rows(151,1,50))').Replace('Rows(1,401,1)','Gate(5,Rows(1,401,1))').Replace('Rows(1,402,1)','Gate(6,Rows(1,402,1))')
$actions=$actions.Replace('var read=view.Page.', 'Observe(1); var read=view.Page.').Replace('Assert.Equal(401,','Observe(5); Assert.Equal(401,').Replace('Assert.Equal(402,','Observe(6); Assert.Equal(402,')
$source=$prefix+$probe.Replace('/*setup*/',$setup).Replace('/*actions*/',$actions)
[IO.File]::WriteAllText("$Out/Store150RecoveryTests.cs",$source)
dotnet test "$Out/$project" -c Release -m:2 -p:NuGetAudit=false -p:BuildProjectReferences=false --filter 'FullyQualifiedName~Store150RecoveryTests.Pending' --results-directory $Out --logger 'trx;LogFileName=probe.trx'
exit $LASTEXITCODE
