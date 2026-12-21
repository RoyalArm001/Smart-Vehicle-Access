param([string]$Revision = 'HEAD', [switch]$NoZip)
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
if (Test-Path $dest) { Remove-Item -LiteralPath $dest -Recurse -Force }
New-Item -ItemType Directory -Force -Path $dest | Out-Null

$stage = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString())
New-Item -ItemType Directory -Force -Path $stage | Out-Null
try {
    $tempZip = Join-Path $stage 'source-export.zip'
    git archive --format=zip --prefix=SmartVehicleAccess/ -o $tempZip HEAD
    if ($LASTEXITCODE) { throw 'Source export failed' }
    Expand-Archive -LiteralPath $tempZip -DestinationPath $stage
    Remove-Item -LiteralPath $tempZip -Force

    $root = "$stage/SmartVehicleAccess"
    $project = "$root/src/Desktop/SmartVehicleAccess.csproj"
    $code = "$root/src/Desktop/Desktop.cs"
    $utf8 = [Text.UTF8Encoding]::new($true)
    [IO.File]::WriteAllText($project,([IO.File]::ReadAllText($project) -replace '<Version>[\d.]+</Version>',"<Version>$version.0</Version>"),$utf8)
    [IO.File]::WriteAllText($code,([IO.File]::ReadAllText($code) -replace 'V1\.\d+', "V$version" -replace '1\.\d+\.0\.0',"$version.0.0"),$utf8)

    if ($NoZip) {
        $unpackedSourceDest = Join-Path $dest 'SmartVehicleAccess-Source'
        Copy-Item -LiteralPath $root -Destination $unpackedSourceDest -Recurse -Force
    } else {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        function Write-Package($folder,$name,$includeRoot) {
            $path = Join-Path $dest $name
            [IO.Compression.ZipFile]::CreateFromDirectory($folder,$path,[IO.Compression.CompressionLevel]::Fastest,$includeRoot)
        }
        Write-Package $root 'SmartVehicleAccess-Source.zip' $true
    }

    $unpackedAppDest = Join-Path $dest 'SmartVehicleAccess-Windows-x64'
    dotnet publish $project -c Release -r win-x64 --self-contained true -p:Platform=x64 -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o $unpackedAppDest
    if ($LASTEXITCODE) { throw 'Publish failed' }

    $exe = Join-Path $unpackedAppDest 'SmartVehicleAccess.exe'
    if ((Get-Item $exe).VersionInfo.FileVersion -ne "$version.0.0") { throw 'Wrong executable version' }
    $check = Start-Process -FilePath $exe -ArgumentList '--check' -WindowStyle Hidden -Wait -PassThru
    if ($check.ExitCode) { throw 'Desktop checks failed' }

    if ($NoZip) {
        $exeHash = (Get-FileHash $exe -Algorithm SHA256).Hash + '  SmartVehicleAccess-Windows-x64/SmartVehicleAccess.exe'
        [IO.File]::WriteAllText((Join-Path $dest 'SHA256SUMS.txt'), $exeHash + "`n", [Text.Encoding]::ASCII)
    } else {
        Write-Package $unpackedAppDest 'SmartVehicleAccess-Windows-x64.zip' $false
        $directExeDest = Join-Path $dest 'SmartVehicleAccess.exe'
        Copy-Item -LiteralPath $exe -Destination $directExeDest -Force
        $hashes = Get-FileHash "$dest/*.zip","$directExeDest" | ForEach-Object { $_.Hash + '  ' + [IO.Path]::GetFileName($_.Path) }
        [IO.File]::WriteAllText((Join-Path $dest 'SHA256SUMS.txt'),($hashes -join "`n")+"`n",[Text.Encoding]::ASCII)
    }
}
finally {
    Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
}
if ($env:GITHUB_OUTPUT) { "tag=$tag" | Add-Content $env:GITHUB_OUTPUT -Encoding utf8 }
Write-Output "Built $tag in $dest"