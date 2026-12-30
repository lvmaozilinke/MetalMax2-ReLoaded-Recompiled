param(
    [string]$RomPath = "C:\Games\MM2R\重装机兵2R意译版（臭鼬蓝蛙）.nds",
    [switch]$ForceRecomp,
    [switch]$Run
)

$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $romForRecomp = Join-Path $PSScriptRoot 'build\mm2r_for_recomp.nds'
    $arm9Sentinel = Join-Path $PSScriptRoot 'build\recompiled\ARM9\func_table.cs'
    $arm7Sentinel = Join-Path $PSScriptRoot 'build\recompiled\ARM7\func_table.cs'
    $ov0Gen = Join-Path $PSScriptRoot 'tools\build_ov0_full.py'
    $ov0Patch = Join-Path $PSScriptRoot 'tools\apply_ov0_patch.py'
    $ov0Image = Join-Path $PSScriptRoot 'recomp\ov0_full.bin'

    $pyCmd = Get-Command py -ErrorAction SilentlyContinue
    $pyExe = $null
    $pyPrefix = @()
    if ($pyCmd) {
        $pyExe = $pyCmd.Source
        $pyPrefix = @('-3.11')
    } else {
        $pyCmd = Get-Command python -ErrorAction SilentlyContinue
        if ($pyCmd) { $pyExe = $pyCmd.Source }
    }

    function Invoke-RepoPython([string]$script, [string[]]$scriptArgs) {
        if (-not $pyExe) { throw "Python 3.11 is required to run $script" }
        & $pyExe @pyPrefix $script @scriptArgs
        if ($LASTEXITCODE -ne 0) { throw "Python script failed: $script" }
    }

    function Ensure-Ov0Patched([string]$sourceRom, [string]$preparedRom) {
        if (-not (Test-Path -LiteralPath $ov0Image)) {
            if (-not (Test-Path -LiteralPath $sourceRom)) {
                throw "recomp\ov0_full.bin is missing and ROM not found at '$sourceRom'. Pass -RomPath to regenerate it."
            }
            Write-Host "[1b/3] Generating decrypted overlay-0 image (recomp\ov0_full.bin)..."
            Write-Host "      (requires Python package: py -3.11 -m pip install unicorn)"
            # Always derive it from the original (unmodified) ROM, not from an already patched prepared ROM.
            Invoke-RepoPython $ov0Gen @($sourceRom, $ov0Image)
        }
        if ((-not (Test-Path -LiteralPath $ov0Patch)) -or (-not (Test-Path -LiteralPath $ov0Image))) {
            throw "Missing overlay-0 patch files: $ov0Patch / $ov0Image"
        }
        Write-Host "[1c/3] Applying decrypted overlay-0 image (recomp\ov0_full.bin)..."
        Invoke-RepoPython $ov0Patch @($preparedRom, $ov0Image)
    }

    if ($ForceRecomp -or -not (Test-Path $arm9Sentinel) -or -not (Test-Path $arm7Sentinel)) {
        Write-Host "[1/3] Running RomPrep..."
        dotnet build (Join-Path $PSScriptRoot 'tools\RomPrep\RomPrep.csproj') -c Release --nologo -v minimal
        if ($LASTEXITCODE -ne 0) { throw "RomPrep build failed." }
        dotnet exec (Join-Path $PSScriptRoot 'tools\RomPrep\bin\Release\net10.0\RomPrep.dll') "$RomPath" "$romForRecomp"
        if ($LASTEXITCODE -ne 0) { throw "RomPrep failed." }

        Ensure-Ov0Patched $RomPath $romForRecomp

        Write-Host "[2/3] Running NDSRecomp (ARM9 & ARM7)..."
        dotnet build (Join-Path $PSScriptRoot 'tools\NDSRecomp\NDSRecomp.csproj') -c Release --nologo -v minimal
        if ($LASTEXITCODE -ne 0) { throw "NDSRecomp build failed." }
        $recompDll = Join-Path $PSScriptRoot 'tools\NDSRecomp\bin\Release\net10.0\NDSRecomp.dll'
        Push-Location (Join-Path $PSScriptRoot 'recomp')
        try {
            dotnet exec $recompDll arm9.toml
            if ($LASTEXITCODE -ne 0) { throw "NDSRecomp ARM9 failed." }
            dotnet exec $recompDll arm7.toml
            if ($LASTEXITCODE -ne 0) { throw "NDSRecomp ARM7 failed." }
        } finally {
            Pop-Location
        }
    } else {
        Write-Host "[1-2/3] Using existing recompiled sources in build\recompiled (use -ForceRecomp to regenerate)."
        if ((-not (Test-Path -LiteralPath $ov0Image)) -and (Test-Path -LiteralPath $romForRecomp)) {
            Ensure-Ov0Patched $RomPath $romForRecomp
        }
    }

    Write-Host "[3/4] Building native UI (mm2r_ui.dll) if needed..."
    . (Join-Path $PSScriptRoot 'tools\NativeUiBuild.ps1')
    if (Test-UiBuildRequired $PSScriptRoot) {
        Invoke-UiBuild $PSScriptRoot
    }

    Write-Host "[4/4] Publishing dist\mm2r.exe..."
    $distDir = Join-Path $PSScriptRoot 'dist'
    $distData = Join-Path $distDir 'data'
    $distLib = Join-Path $distDir 'lib'
    $distLog = Join-Path $distDir 'log'
    New-Item -ItemType Directory -Force -Path $distDir, $distData, $distLib, $distLog | Out-Null
    dotnet publish (Join-Path $PSScriptRoot 'src\host\mm2r.csproj') -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -p:PublishReadyToRun=false -o $distDir --nologo -v minimal
    if ($LASTEXITCODE -ne 0) { throw "Host publish failed." }
    function Copy-IfChanged([string]$src, [string]$dst) {
        if (Test-Path -LiteralPath $dst) {
            if ((Get-FileHash -LiteralPath $src).Hash -eq (Get-FileHash -LiteralPath $dst).Hash) { return }
        }
        Copy-Item -LiteralPath $src -Destination $dst -Force
    }
    Copy-Item $RomPath (Join-Path $distData 'mm2r.nds') -Force

    foreach ($ui in @(
        (Join-Path $PSScriptRoot 'src\ui\build\out\mm2r_ui.dll'),
        (Join-Path $PSScriptRoot 'src\ui\build-mingw-ninja\out\mm2r_ui.dll'))) {
        if (Test-Path $ui) {
            Copy-IfChanged $ui (Join-Path $distLib 'mm2r_ui.dll')
            break
        }
    }
    foreach ($sdl in @(
        (Join-Path $PSScriptRoot 'src\ui\build\_deps\sdl3-build\Release\SDL3.dll'),
        (Join-Path $PSScriptRoot 'src\ui\build\_deps\sdl3-build\SDL3.dll'),
        (Join-Path $PSScriptRoot 'src\ui\build-mingw-ninja\_deps\sdl3-build\SDL3.dll'))) {
        if (Test-Path $sdl) {
            Copy-IfChanged $sdl (Join-Path $distLib 'SDL3.dll')
            break
        }
    }
    $libusb = Join-Path $PSScriptRoot 'src\ui\third_party\libusb\bin\libusb-1.0.dll'
    if (Test-Path $libusb) {
        Copy-IfChanged $libusb (Join-Path $distLib 'libusb-1.0.dll')
    }
    # Clean stray runtime DLLs/PDBs from dist root so only mm2r.exe and folders remain
    Get-ChildItem $distDir -File -ErrorAction SilentlyContinue | Where-Object {
        $_.Name -ne 'mm2r.exe' -and $_.Extension -in '.dll', '.pdb', '.xml'
    } | Remove-Item -Force -ErrorAction SilentlyContinue

    Write-Host "Build succeeded: $(Join-Path $distDir 'mm2r.exe')"
    if ($Run) {
        & (Join-Path $distDir 'mm2r.exe')
    }
} finally {
    Pop-Location
}
