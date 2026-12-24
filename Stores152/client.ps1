# Из корня Clayzor. Build и Load — каталоги Release тестов для компиляции и исполнения.
param([string]$Build,[string]$Load,[string]$Out,[switch]$DirectoryOnly,[switch]$Modern,[switch]$Reuse)
$ErrorActionPreference='Stop'
$Build=(Resolve-Path $Build).Path
$Load=(Resolve-Path $Load).Path
$client=Join-Path $Out 'bin/Release/net10.0/LegacyClient.dll'
if(!$Reuse) {
    New-Item -ItemType Directory -Path $Out -ErrorAction Stop | Out-Null
    Copy-Item "$PSScriptRoot/Legacy.cs.txt" "$Out/Program.cs"
    Copy-Item "$PSScriptRoot/../ClayGridTestDbFakes.cs" $Out
    $define=if($DirectoryOnly){'DIRECTORY'}else{''}
    $refs=foreach($name in 'Clayzor.Lib.DALC','Clayzor.Lib.Entities','Clayzor.Lib.Web.Controls','Clayzor.Lib.Web.DBSelect','Microsoft.Data.SqlClient','Dapper'){
        "<Reference Include='$name'><HintPath>$Build/$name.dll</HintPath></Reference>"
    }
    "<Project Sdk='Microsoft.NET.Sdk'><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><DefineConstants>$define</DefineConstants></PropertyGroup><ItemGroup><FrameworkReference Include='Microsoft.AspNetCore.App'/>$refs</ItemGroup></Project>" | Set-Content "$Out/LegacyClient.csproj"
    dotnet build "$Out/LegacyClient.csproj" -c Release -p:NuGetAudit=false
    if($LASTEXITCODE){throw 'build'}
}
$run=Join-Path $Out ("run-"+[guid]::NewGuid())
New-Item -ItemType Directory $run | Out-Null
Copy-Item "$Load/*.dll" $run
Copy-Item "$Load/runtimes" $run -Recurse
Copy-Item $client $run
$name='Clayzor.Lib.Web.Controls.Tests'
Copy-Item "$Load/$name.deps.json","$Load/$name.runtimeconfig.json" $run
$mode=if($Modern){'modern'}else{'legacy'}
dotnet exec --depsfile "$run/$name.deps.json" --runtimeconfig "$run/$name.runtimeconfig.json" "$run/LegacyClient.dll" $mode
if($LASTEXITCODE){throw "client $LASTEXITCODE"}
