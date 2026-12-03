[CmdletBinding()]
param(
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $RepoRoot

try {
    $EarWebIndex = Join-Path $RepoRoot "ear-web\res\index.html"
    if (-not (Test-Path $EarWebIndex)) {
        Write-Host "==> Fetching upstream radiance-project/ear-web assets..." -ForegroundColor Cyan
        git clone --depth 1 https://github.com/radiance-project/ear-web.git (Join-Path $RepoRoot "ear-web")
        if ($LASTEXITCODE -ne 0) { throw "Failed to clone radiance-project/ear-web" }
    }

    if (-not $SkipTests) {
        Write-Host "==> Running unit test suite (Release)..." -ForegroundColor Cyan
        dotnet test "src\EarPC.slnx" -c Release
        if ($LASTEXITCODE -ne 0) { throw "dotnet test failed with exit code $LASTEXITCODE" }
    }

    $DistDir = Join-Path $RepoRoot "dist\windows"
    New-Item -ItemType Directory -Force -Path $DistDir | Out-Null

    $PortableExeOut = Join-Path $DistDir "NothingEarPC-Portable-win-x64.exe"
    $RunningLock = Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $PortableExeOut }
    if ($RunningLock) {
        throw "Cannot overwrite '$PortableExeOut' while it is running (PID $($RunningLock.Id)). Quit it from the System Tray and re-run."
    }

    $PortableStage = Join-Path $DistDir "portable-stage"
    $PortableZipStage = Join-Path $DistDir "portable-zip"
    $InstallerPayload = Join-Path $DistDir "installer-payload"
    $InstallerOut = Join-Path $DistDir "installer-out"

    foreach ($dir in @($PortableStage, $PortableZipStage, $InstallerPayload, $InstallerOut)) {
        if (Test-Path $dir) {
            Remove-Item -Recurse -Force $dir
        }
    }

    Write-Host "==> Publishing Portable single-file executable..." -ForegroundColor Cyan
    dotnet publish "src\EarPC.App\EarPC.App.csproj" `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -p:PortableBuild=true `
        -p:PublishSingleFile=true `
        -p:EnableCompressionInSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -o $PortableStage
    if ($LASTEXITCODE -ne 0) { throw "Portable publish failed with exit code $LASTEXITCODE" }

    $PortableExeOut = Join-Path $DistDir "NothingEarPC-Portable-win-x64.exe"
    Copy-Item (Join-Path $PortableStage "NothingEarPC.exe") $PortableExeOut -Force

    New-Item -ItemType Directory -Force -Path $PortableZipStage | Out-Null
    Copy-Item $PortableExeOut (Join-Path $PortableZipStage "NothingEarPC.exe") -Force
    Set-Content -Path (Join-Path $PortableZipStage "portable.mode") -Value "Portable mode enabled. User data is stored in .\data\" -Encoding UTF8
    Set-Content -Path (Join-Path $PortableZipStage "README.txt") -Value @"
Nothing Ear (PC) - Portable Edition
===================================
Run NothingEarPC.exe directly. Settings and WebView2 cache are stored in .\data\ beside the executable.
Requires Microsoft Edge WebView2 Runtime (preinstalled on Windows 11 and modern Windows 10).
"@ -Encoding UTF8

    $PortableZipOut = Join-Path $DistDir "NothingEarPC-Portable-win-x64.zip"
    Compress-Archive -Path (Join-Path $PortableZipStage "*") -DestinationPath $PortableZipOut -Force

    Write-Host "==> Publishing self-contained payload for MSI installer..." -ForegroundColor Cyan
    dotnet publish "src\EarPC.App\EarPC.App.csproj" `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:EnableCompressionInSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -o $InstallerPayload
    if ($LASTEXITCODE -ne 0) { throw "Installer payload publish failed with exit code $LASTEXITCODE" }

    Write-Host "==> Building Windows Installer (.msi) via WiX..." -ForegroundColor Cyan
    dotnet build "packaging\EarPC.Installer\EarPC.Installer.wixproj" `
        -c Release `
        -p:PublishDir="$InstallerPayload" `
        -o $InstallerOut
    if ($LASTEXITCODE -ne 0) { throw "WiX MSI build failed with exit code $LASTEXITCODE" }

    $BuiltMsi = Get-ChildItem -Path $InstallerOut -Filter "*.msi" -Recurse | Select-Object -First 1
    if (-not $BuiltMsi) { throw "No .msi file produced in $InstallerOut" }

    $FinalMsiOut = Join-Path $DistDir "NothingEarPC-Setup-win-x64.msi"
    Copy-Item $BuiltMsi.FullName $FinalMsiOut -Force

    # Clean intermediate staging directories so dist/ contains clean release deliverables
    Remove-Item -Recurse -Force $PortableStage, $PortableZipStage, $InstallerPayload, $InstallerOut

    Write-Host "==> Writing SHA256SUMS.txt..." -ForegroundColor Cyan
    $ReleaseNames = @(
        "NothingEarPC-Portable-win-x64.exe",
        "NothingEarPC-Portable-win-x64.zip",
        "NothingEarPC-Setup-win-x64.msi"
    )
    $Artifacts = $ReleaseNames | ForEach-Object { Get-Item (Join-Path $DistDir $_) }
    $HashLines = foreach ($f in $Artifacts) {
        $hash = (Get-FileHash -Path $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        "$hash  $($f.Name)"
    }
    Set-Content -Path (Join-Path $DistDir "SHA256SUMS.txt") -Value $HashLines -Encoding ASCII

    Write-Host "==> Release build complete:" -ForegroundColor Green
    $Artifacts | Format-Table Name, Length
}
finally {
    Pop-Location
}
