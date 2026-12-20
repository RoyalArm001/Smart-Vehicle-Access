param([string]$Revision = 'HEAD')
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$base = 'eacf3ae9c5abfc40ac2b878708a01c776cebefd8'
$headId = git rev-parse HEAD
if ($LASTEXITCODE -or (git rev-parse $Revision) -ne $headId) { throw 'Checkout mismatch' }
git merge-base --is-ancestor $base HEAD
if ($LASTEXITCODE) { throw 'Full main history required' }
$count = git rev-list --first-parent --count "$base..HEAD"
if ($LASTEXITCODE) { throw 'Cannot calculate version' }
$version = '1.' + (4 + [int]$count)
$tag = "v$version"
$dest = Join-Path $PSScriptRoot "out/$tag"
New-Item -ItemType Directory -Force -Path $dest | Out-Null
git archive --format=zip --prefix=SmartVehicleAccess/ -o "$dest/SmartVehicleAccess-Source.zip" HEAD
if ($LASTEXITCODE) { throw 'Source export failed' }
$stage = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString())
Expand-Archive -LiteralPath "$dest/SmartVehicleAccess-Source.zip" -DestinationPath $stage
$root = "$stage/SmartVehicleAccess"
$project = "$root/src/Desktop/SmartVehicleAccess.csproj"
$code = "$root/src/Desktop/Desktop.cs"
$utf8 = [Text.UTF8Encoding]::new($true)
[IO.File]::WriteAllText($project,([IO.File]::ReadAllText($project) -replace '<Version>[\d.]+</Version>',"<Version>$version.0</Version>"),$utf8)
[IO.File]::WriteAllText($code,([IO.File]::ReadAllText($code) -replace 'V1\.\d+', "V$version" -replace '1\.\d+\.0\.0',"$version.0.0"),$utf8)
Add-Type -AssemblyName System.IO.Compression.FileSystem
function Write-Package($folder,$name,$includeRoot) {
    $path = Join-Path $stage $name
    [IO.Compression.ZipFile]::CreateFromDirectory($folder,$path,[IO.Compression.CompressionLevel]::Fastest,$includeRoot)
    Copy-Item -LiteralPath $path -Destination $dest -Force
}
Write-Package $root 'SmartVehicleAccess-Source.zip' $true
dotnet publish $project -c Release -r win-x64 --self-contained true -p:Platform=x64 -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o "$stage/app"
if ($LASTEXITCODE) { throw 'Publish failed' }
$exe = "$stage/app/SmartVehicleAccess.exe"
if ((Get-Item $exe).VersionInfo.FileVersion -ne "$version.0.0") { throw 'Wrong executable version' }
$check = Start-Process -FilePath $exe -ArgumentList '--check' -WindowStyle Hidden -Wait -PassThru
if ($check.ExitCode) { throw 'Desktop checks failed' }
Write-Package "$stage/app" 'SmartVehicleAccess-Windows-x64.zip' $false
$hashes = Get-FileHash "$dest/*.zip" | ForEach-Object { $_.Hash + '  ' + [IO.Path]::GetFileName($_.Path) }
[IO.File]::WriteAllText("$dest/SHA256SUMS.txt",($hashes -join "`n")+"`n",[Text.Encoding]::ASCII)
if ($env:GITHUB_OUTPUT) { "tag=$tag" | Add-Content $env:GITHUB_OUTPUT -Encoding utf8 }
Write-Output "Built $tag in $dest"
