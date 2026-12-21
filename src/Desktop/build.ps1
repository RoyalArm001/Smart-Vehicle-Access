$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$outDir = Join-Path $PSScriptRoot "bin\publish-local"
dotnet publish "SmartVehicleAccess.csproj" -c Release -r win-x64 --self-contained true -p:Platform=x64 -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o $outDir
if ($LASTEXITCODE) { throw "Compilation failed" }
$exe = Join-Path $outDir "SmartVehicleAccess.exe"
$check = Start-Process -FilePath $exe -ArgumentList '--check' -WindowStyle Hidden -Wait -PassThru
if ($check.ExitCode) { throw "UI check failed: $($check.ExitCode)" }
Compress-Archive -LiteralPath $exe,Lucide-LICENSE.txt -DestinationPath Smart-Vehicle-Access-Windows-x64.zip -Force
Get-FileHash $exe | Format-List Hash
