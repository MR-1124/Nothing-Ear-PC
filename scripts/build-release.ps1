[CmdletBinding()]
param(
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $RepoRoot

function Get-PropsValue([string]$Name, [string]$Default) {
    $propsPath = Join-Path $RepoRoot "Directory.Build.props"
    if (Test-Path $propsPath) {
        [xml]$xml = Get-Content $propsPath -Raw
        $node = $xml.Project.PropertyGroup.$Name | Where-Object { $_ } | Select-Object -First 1
        if ($node) { return $node.Trim() }
    }
    return $Default
}

try {
    $AppVersion = Get-PropsValue "AppVersion" "2.0.0"
    $EarWebCommit = Get-PropsValue "EarWebCommit" "108c85457722f10475873f84425964cc0414bd1f"

    $EarWebDir = Join-Path $RepoRoot "ear-web"
    $EarWebIndex = Join-Path $EarWebDir "res\index.html"
    if (-not (Test-Path $EarWebIndex)) {
        Write-Host "==> Fetching upstream radiance-project/ear-web ($EarWebCommit) assets..." -ForegroundColor Cyan
        New-Item -ItemType Directory -Force -Path $EarWebDir | Out-Null
        git init $EarWebDir | Out-Null
        git -C $EarWebDir remote add origin https://github.com/radiance-project/ear-web.git
        git -C $EarWebDir fetch --depth 1 origin $EarWebCommit
        if ($LASTEXITCODE -ne 0) { throw "Failed to fetch radiance-project/ear-web at $EarWebCommit" }
        git -C $EarWebDir checkout FETCH_HEAD
        if ($LASTEXITCODE -ne 0) { throw "Failed to checkout radiance-project/ear-web at $EarWebCommit" }
    }

    $OptimizeScript = Join-Path $PSScriptRoot "optimize-ear-web.py"
    $PythonCmd = Get-Command python -ErrorAction SilentlyContinue
    if (-not $PythonCmd) { $PythonCmd = Get-Command python3 -ErrorAction SilentlyContinue }
    if ($PythonCmd -and (Test-Path $OptimizeScript)) {
        Write-Host "==> Optimizing ear-web WebP assets..." -ForegroundColor Cyan
        & $PythonCmd.Source $OptimizeScript $EarWebDir
        if ($LASTEXITCODE -ne 0) {
            Write-Host "==> Warning: optimize-ear-web.py exited with $LASTEXITCODE; continuing with unoptimized assets." -ForegroundColor Yellow
        }
    }
    elseif (Test-Path $OptimizeScript) {
        Write-Host "==> Python not found in PATH; skipping ear-web WebP optimization." -ForegroundColor Yellow
    }

    if (-not $SkipTests) {
        Write-Host "==> Running unit test suite (Release)..." -ForegroundColor Cyan
        dotnet test "src\EarPC.slnx" -c Release --nologo
        if ($LASTEXITCODE -ne 0) { throw "dotnet test failed with exit code $LASTEXITCODE" }
    }

    $DistDir = Join-Path $RepoRoot "dist\windows"
    New-Item -ItemType Directory -Force -Path $DistDir | Out-Null

    $PortableExeOut = Join-Path $DistDir "NothingEarPC-Portable-win-x64.exe"
    $SlimExeOut = Join-Path $DistDir "NothingEarPC-Portable-Slim-win-x64.exe"
    $RunningLock = Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $PortableExeOut -or $_.Path -eq $SlimExeOut }
    if ($RunningLock) {
        throw "Cannot overwrite '$PortableExeOut' while it is running (PID $($RunningLock.Id)). Quit it from the System Tray and re-run."
    }

    $PortableStage = Join-Path $DistDir "portable-stage"
    $SlimStage = Join-Path $DistDir "slim-stage"
    $PortableZipStage = Join-Path $DistDir "portable-zip"
    $InstallerPayload = Join-Path $DistDir "installer-payload"
    $InstallerOut = Join-Path $DistDir "installer-out"

    foreach ($dir in @($PortableStage, $SlimStage, $PortableZipStage, $InstallerPayload, $InstallerOut)) {
        if (Test-Path $dir) {
            Remove-Item -Recurse -Force $dir
        }
    }

    Write-Host "==> Publishing Portable single-file executable (v$AppVersion)..." -ForegroundColor Cyan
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

    Copy-Item (Join-Path $PortableStage "NothingEarPC.exe") $PortableExeOut -Force

    Write-Host "==> Publishing Portable Slim (framework-dependent) executable (v$AppVersion)..." -ForegroundColor Cyan
    dotnet publish "src\EarPC.App\EarPC.App.csproj" `
        -c Release `
        -r win-x64 `
        --no-self-contained `
        -p:PortableBuild=true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -o $SlimStage
    if ($LASTEXITCODE -ne 0) { throw "Portable Slim publish failed with exit code $LASTEXITCODE" }

    Copy-Item (Join-Path $SlimStage "NothingEarPC.exe") $SlimExeOut -Force

    New-Item -ItemType Directory -Force -Path $PortableZipStage | Out-Null
    Copy-Item $PortableExeOut (Join-Path $PortableZipStage "NothingEarPC.exe") -Force
    Copy-Item (Join-Path $RepoRoot "LICENSE") (Join-Path $PortableZipStage "LICENSE") -Force
    Set-Content -Path (Join-Path $PortableZipStage "portable.mode") -Value "Portable mode enabled. User data is stored in .\data\" -Encoding UTF8
    Set-Content -Path (Join-Path $PortableZipStage "README.txt") -Value @"
Nothing Ear (PC) v$AppVersion - Portable Edition
================================================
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

    Write-Host "==> Building Windows Installer (.msi) via WiX (v$AppVersion)..." -ForegroundColor Cyan
    dotnet build "packaging\EarPC.Installer\EarPC.Installer.wixproj" `
        -c Release `
        -p:PublishDir="$InstallerPayload" `
        -p:AppVersion="$AppVersion" `
        -o $InstallerOut
    if ($LASTEXITCODE -ne 0) { throw "WiX MSI build failed with exit code $LASTEXITCODE" }

    $BuiltMsi = Get-ChildItem -Path $InstallerOut -Filter "*.msi" -Recurse | Select-Object -First 1
    if (-not $BuiltMsi) { throw "No .msi file produced in $InstallerOut" }

    $FinalMsiOut = Join-Path $DistDir "NothingEarPC-Setup-win-x64.msi"
    Copy-Item $BuiltMsi.FullName $FinalMsiOut -Force

    # Optional Authenticode code signing (enabled when EARPC_CERT_PFX is set).
    if (-not [string]::IsNullOrWhiteSpace($env:EARPC_CERT_PFX) -and (Test-Path $env:EARPC_CERT_PFX)) {
        $signtool = Get-Command signtool -ErrorAction SilentlyContinue
        if ($signtool) {
            $tsUrl = if ([string]::IsNullOrWhiteSpace($env:EARPC_TIMESTAMP_URL)) { "http://timestamp.digicert.com" } else { $env:EARPC_TIMESTAMP_URL }
            Write-Host "==> Signing Windows deliverables with Authenticode..." -ForegroundColor Cyan
            foreach ($target in @($PortableExeOut, $SlimExeOut, $FinalMsiOut)) {
                $signArgs = @("sign", "/fd", "SHA256", "/f", $env:EARPC_CERT_PFX, "/tr", $tsUrl, "/td", "SHA256")
                if (-not [string]::IsNullOrEmpty($env:EARPC_CERT_PASSWORD)) {
                    $signArgs += @("/p", $env:EARPC_CERT_PASSWORD)
                }
                $signArgs += $target
                & $signtool.Source @signArgs
                if ($LASTEXITCODE -ne 0) { throw "signtool failed for $target with exit code $LASTEXITCODE" }
            }
        }
        else {
            Write-Host "==> EARPC_CERT_PFX set, but signtool.exe was not found in PATH; skipping signing." -ForegroundColor Yellow
        }
    }

    # Clean intermediate staging directories so dist/ contains clean release deliverables
    Remove-Item -Recurse -Force $PortableStage, $SlimStage, $PortableZipStage, $InstallerPayload, $InstallerOut

    Write-Host "==> Writing SHA256SUMS.txt (LF)..." -ForegroundColor Cyan
    $ReleaseNames = @(
        "NothingEarPC-Portable-win-x64.exe",
        "NothingEarPC-Portable-Slim-win-x64.exe",
        "NothingEarPC-Portable-win-x64.zip",
        "NothingEarPC-Setup-win-x64.msi"
    )
    $Artifacts = $ReleaseNames | ForEach-Object { Get-Item (Join-Path $DistDir $_) }
    $HashLines = foreach ($f in $Artifacts) {
        $hash = (Get-FileHash -Path $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        "$hash  $($f.Name)"
    }
    $HashText = ($HashLines -join "`n") + "`n"
    [System.IO.File]::WriteAllText((Join-Path $DistDir "SHA256SUMS.txt"), $HashText, [System.Text.Encoding]::ASCII)

    Write-Host "==> Release build complete:" -ForegroundColor Green
    $Artifacts | Format-Table Name, Length
}
finally {
    Pop-Location
}
