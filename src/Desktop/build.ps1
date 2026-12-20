$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$exe = "Smart Vehicle Access V1.5.exe"
& "$fx\csc.exe" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /win32icon:Brand.ico /resource:Brand.ico,Brand.ico "/out:$exe" "/lib:$fx\WPF" /r:System.Net.Http.dll,System.Xml.Linq.dll,WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll,System.Xaml.dll Desktop.cs Catalog.cs Records.cs Design.cs Vectors.cs Hikvision.cs
if ($LASTEXITCODE) { throw "Compilation failed" }
$check = Start-Process -FilePath (Resolve-Path $exe).Path -ArgumentList '--check' -WindowStyle Hidden -Wait -PassThru
if ($check.ExitCode) {throw "UI check failed: $($check.ExitCode)"}
Compress-Archive -LiteralPath $exe,Lucide-LICENSE.txt -DestinationPath Smart-Vehicle-Access-V1.5-Native-Windows-x64.zip -Force
Get-FileHash $exe | Format-List Hash

