param([string]$EngineZip)
$ErrorActionPreference = 'Stop'
$dist = Join-Path $PSScriptRoot 'dist'
$app = Join-Path $dist 'MiniDownload'
$release = 'aria2-1.37.0-win-64bit-build1'
$sha256 = '67D015301EEF0B612191212D564C5BB0A14B5B9C4796B76454276A4D28D9B288'
New-Item -ItemType Directory -Force -Path $app | Out-Null
if (!$EngineZip) {
    $EngineZip = Join-Path $dist 'aria2.zip'
    if (!(Test-Path -LiteralPath $EngineZip)) {
        $url = "https://github.com/aria2/aria2/releases/download/release-1.37.0/$release.zip"
        $partial = "$EngineZip.partial"
        Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $partial
        if ((Get-FileHash -LiteralPath $partial).Hash -ne $sha256) { throw 'Invalid aria2 archive checksum.' }
        Move-Item -LiteralPath $partial -Destination $EngineZip -Force
    }
}
if ((Get-FileHash -LiteralPath $EngineZip).Hash -ne $sha256) { throw 'Invalid aria2 archive checksum.' }
$stage = New-Item -ItemType Directory -Path (Join-Path $dist ('build-' + [guid]::NewGuid().ToString('N')))
try {
    $package = Join-Path $stage.FullName 'MiniDownload'
    Expand-Archive -LiteralPath $EngineZip -DestinationPath $package
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $sources = (Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs').FullName
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /warnaserror+ /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.Net.Http.dll "/out:$package\MiniDownload.exe" $sources
    if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
    $archive = Join-Path $stage.FullName 'MiniDownload-win-x64.zip'
    Compress-Archive -LiteralPath $package -DestinationPath $archive
    foreach ($file in Get-ChildItem -LiteralPath $package -Recurse -File) {
        $target = Join-Path $app ($file.FullName.Substring($package.Length + 1))
        if ((Test-Path -LiteralPath $target) -and ((Get-FileHash -LiteralPath $target).Hash -eq (Get-FileHash -LiteralPath $file.FullName).Hash)) { continue }
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $target -Force
    }
    Move-Item -LiteralPath $archive -Destination (Join-Path $dist 'MiniDownload-win-x64.zip') -Force
}
finally {
    $resolved = (Resolve-Path -LiteralPath $stage.FullName).Path
    if ((Split-Path -Parent $resolved) -eq (Resolve-Path -LiteralPath $dist).Path -and $stage.Name -match '^build-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
Write-Output (Join-Path $app 'MiniDownload.exe')
