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
$body=[IO.File]::ReadAllText("$tests/StoreSearchFormTests.cs")
$start=$body.IndexOf('    public async Task SizeBoundary(int size)')
$stop=$body.IndexOf('    /// <summary>Сокращение выдачи',$start)
if($start -lt 0 -or $stop -lt 0){throw 'SizeBoundary'}
$method=$body.Substring($start,$stop-$start)
$prefix=$body.Substring(0,$body.IndexOf('    /// <summary>Единственный счётчик'))
$prefix+=($body.Split([char]10) | Where-Object { $_ -match 'private static ScriptEntry Actor' }) + [Environment]::NewLine
$attributes=$body.Substring($body.LastIndexOf('    [Theory]',$start),$start-$body.LastIndexOf('    [Theory]',$start))
$head=$method.Substring(0,$method.IndexOf('        await using var view'))
$actions=$method.Substring($method.IndexOf('        await using var view'))
$boundary='        view.Check(1,size,11);'
$i=$actions.IndexOf($boundary)+$boundary.Length
if($i -lt $boundary.Length){throw 'boundary'}
$setup=$actions.Substring(0,$i).Replace('Rows(9,1,size)','new ScriptEntry{Rows=Rows(9,1,size).Rows, Started=started, Release=release}')
$tail=$actions.Substring($i,$actions.LastIndexOf('    }')-$i)
$probe=Get-Content "$PSScriptRoot/Hold.cs.txt" -Raw
$tail=$tail.Replace('view.Check(1,size,9);','view.Check(1,size,9); Observe(9,3);')
$probe=$probe.Replace('/*setup*/',$setup).Replace('/*tail*/',$tail)
$prefix=$prefix.Replace('public sealed class StoreSearchFormTests','public sealed class StoreSearchFormTests(Xunit.Abstractions.ITestOutputHelper trace)')
$source=$prefix+$attributes+$head+$probe+"`n}`n`n"+$nav.Substring($begin,$end-$begin+2)
[IO.File]::WriteAllText("$Out/StoreSearchFormTests.cs",$source)
dotnet test "$Out/$project" -c Release -m:2 -p:NuGetAudit=false -p:BuildProjectReferences=false --filter 'FullyQualifiedName~StoreSearchFormTests.SizeBoundary' --results-directory $Out --logger 'trx;LogFileName=probe.trx'
exit $LASTEXITCODE
