# Только отражение контракта. Методы исходного класса не вызываются.
param([Parameter(Mandatory)][string]$Source,[Parameter(Mandatory)][string]$Out)
$ErrorActionPreference='Stop'
if((Get-FileHash $Source).Hash -ne '034A4FB073A7C20EE844B56C76236253E54CB74EC91F6E80BECE78F5D363B29C'){throw 'Expected ef702c19 srv.asmx.cs'}
$csc="$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
$wsdl="${env:ProgramFiles(x86)}/Microsoft SDKs/Windows/v10.0A/bin/NETFX 4.8 Tools/wsdl.exe"
$Source=(Resolve-Path $Source).Path
$Out=(New-Item -ItemType Directory $Out -ErrorAction Stop).FullName
Get-Content "$PSScriptRoot/Metadata.cs.txt" -Raw |Set-Content "$Out\Metadata.cs" -Encoding utf8BOM
& $csc /nologo /codepage:1251 /r:System.Web.Services.dll /r:System.Web.dll /r:System.Data.dll "/out:$Out\metadata.exe" "$Out\Metadata.cs" $Source
if($LASTEXITCODE){throw 'compile legacy'}
& "$Out\metadata.exe" "$Out\legacy.wsdl"
if($LASTEXITCODE){throw 'reflect'}
foreach($protocol in 'SOAP','SOAP12'){
    & $wsdl /nologo "/protocol:$protocol" "/namespace:Legacy$protocol" "/out:$Out\$protocol.cs" "$Out\legacy.wsdl"
    if($LASTEXITCODE){throw $protocol}
}
Get-Content "$PSScriptRoot/Client.cs.txt" -Raw |Set-Content "$Out\Client.cs" -Encoding utf8BOM
& $csc /nologo /r:System.Web.Services.dll /r:Microsoft.CSharp.dll "/out:$Out\client.exe" "$Out\Client.cs" "$Out\SOAP.cs" "$Out\SOAP12.cs"
if($LASTEXITCODE){throw 'compile client'}
Get-FileHash "$Out\legacy.wsdl" |ForEach-Object Hash
