function Test-UiExport([string]$path) {
    if (-not (Test-Path $path)) { return $false }
    try {
        $bytes = [System.IO.File]::ReadAllBytes($path)
        $text = [System.Text.Encoding]::ASCII.GetString($bytes)
        return $text.Contains('mm2r_ui_init')
    } catch {
        return $false
    }
}

function Get-UiSourceNewest([string]$root) {
    $uiDir = Join-Path $root 'src\ui'
    $files = @()
    foreach ($sub in @('src', 'cmake', 'res')) {
        $p = Join-Path $uiDir $sub
        if (Test-Path $p) {
            $files += @(Get-ChildItem $p -Recurse -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension -ne '.md' })
        }
    }
    $cmakeLists = Join-Path $uiDir 'CMakeLists.txt'
    if (Test-Path $cmakeLists) { $files += @(Get-Item $cmakeLists) }
    if ($files.Count -eq 0) { return [datetime]::MinValue }
    return ($files | Measure-Object -Property LastWriteTime -Maximum).Maximum
}

function Get-FetchContentArgs {
    $argsList = @()
    $candidates = @(
        @{ Name = 'SDL3';     Path = 'C:/Games/MM3/MM3-StaticRecomp/src/ui/build/_deps/sdl3-src' },
        @{ Name = 'FREETYPE'; Path = 'C:/Games/MM3/MM3-StaticRecomp/src/ui/build/_deps/freetype-src' },
        @{ Name = 'RMLUI';    Path = 'C:/Games/MM3/work/rmlui_ref' }
    )
    foreach ($c in $candidates) {
        if (Test-Path -LiteralPath $c.Path) {
            $argsList += "-DFETCHCONTENT_SOURCE_DIR_$($c.Name)=$($c.Path)"
        }
    }
    return $argsList
}

function Invoke-UiBuild([string]$root) {
    $uiDir = Join-Path $root 'src\ui'
    $uiBuild = Join-Path $uiDir 'build'
    $uiOut = Join-Path $uiBuild 'out\mm2r_ui.dll'

    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $vsRoot = $null
    if (Test-Path -LiteralPath $vswhere) {
        $vsRoot = & $vswhere -latest -prerelease -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    }
    $vcvars = $null
    $cmake = $null
    if ($vsRoot) {
        $vcvars = Get-Item -LiteralPath (Join-Path $vsRoot 'VC\Auxiliary\Build\vcvars64.bat') -ErrorAction SilentlyContinue
        $candidate = Join-Path $vsRoot 'Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe'
        if (Test-Path -LiteralPath $candidate) { $cmake = $candidate }
    }
    $toolBin = 'D:\tools\mingw64\bin'
    if (-not $cmake) {
        $cmd = Get-Command cmake.exe -ErrorAction SilentlyContinue
        if ($cmd) { $cmake = $cmd.Source }
        elseif (Test-Path "$toolBin\cmake.exe") { $cmake = "$toolBin\cmake.exe" }
        else { throw 'CMake not found; cannot build native UI.' }
    }
    Write-Host "  cmake: $cmake"
    if ($vcvars) { Write-Host "  vcvars: $($vcvars.FullName)" }

    $fetchArgs = @(Get-FetchContentArgs)
    if ($fetchArgs.Count -gt 0) {
        Write-Host "  Local FetchContent cache: $($fetchArgs -join ' ')"
    }

    if ($vcvars) {
        $fetchCli = ($fetchArgs | ForEach-Object { "`"$_`"" }) -join ' '
        $configure = "`"$cmake`" -S `"$uiDir`" -B `"$uiBuild`" -DCMAKE_BUILD_TYPE=Release $fetchCli"
        $build = "`"$cmake`" --build `"$uiBuild`" --config Release -j 8"
        $cmdLine = "call `"$($vcvars.FullName)`" >nul && $configure && $build"
        & cmd.exe /c $cmdLine
        if ($LASTEXITCODE -ne 0) { throw 'Native UI build failed (MSVC).' }
        $msvcSdl = Join-Path $uiBuild '_deps\sdl3-build\Release\SDL3.dll'
        $stdSdl = Join-Path $uiBuild '_deps\sdl3-build\SDL3.dll'
        if ((Test-Path -LiteralPath $msvcSdl) -and -not (Test-Path -LiteralPath $stdSdl)) {
            Copy-Item -LiteralPath $msvcSdl -Destination $stdSdl -Force
        } elseif (Test-Path -LiteralPath $msvcSdl) {
            Copy-Item -LiteralPath $msvcSdl -Destination $stdSdl -Force
        }
    } else {
        if (Test-Path (Join-Path $toolBin 'g++.exe')) { $env:Path = "$toolBin;$env:Path" }
        $gcc = Get-Command gcc.exe -ErrorAction SilentlyContinue
        $gxx = Get-Command g++.exe -ErrorAction SilentlyContinue
        $ninja = Get-Command ninja.exe -ErrorAction SilentlyContinue
        if (-not $gcc -or -not $gxx -or -not $ninja) {
            throw 'Native UI build requires Visual Studio C++ Build Tools or MinGW GCC + Ninja on PATH.'
        }
        $uiBuild = Join-Path $uiDir 'build-mingw-ninja'
        $uiOut = Join-Path $uiBuild 'out\mm2r_ui.dll'
        Write-Host "  Ninja + MinGW: $($gxx.Source)"
        & $cmake -S $uiDir -B $uiBuild -G Ninja -DCMAKE_BUILD_TYPE=Release "-DCMAKE_C_COMPILER=$($gcc.Source)" "-DCMAKE_CXX_COMPILER=$($gxx.Source)" "-DCMAKE_MAKE_PROGRAM=$($ninja.Source)" @fetchArgs
        if ($LASTEXITCODE -ne 0) { throw 'UI CMake configure failed (MinGW + Ninja).' }
        & $cmake --build $uiBuild --config Release -j 8
        if ($LASTEXITCODE -ne 0) { throw 'Native UI build failed (MinGW + Ninja).' }
        $publishUi = Join-Path $uiDir 'build\out'
        $publishSdl = Join-Path $uiDir 'build\_deps\sdl3-build'
        New-Item -ItemType Directory -Force $publishUi, $publishSdl | Out-Null
        Copy-Item -LiteralPath $uiOut -Destination $publishUi -Force
        Copy-Item -LiteralPath (Join-Path $uiBuild '_deps\sdl3-build\SDL3.dll') -Destination $publishSdl -Force
    }

    if ($LASTEXITCODE -ne 0) { throw 'Native UI build failed (mm2r_ui.dll).' }
    if (-not (Test-Path $uiOut)) { throw "mm2r_ui.dll not found after build: $uiOut" }
    if (-not (Test-UiExport $uiOut)) {
        throw 'Built mm2r_ui.dll is missing mm2r_ui_init export; check src\ui.'
    }
    Write-Host "  Native UI updated: $uiOut ($((Get-Item $uiOut).Length) bytes)"
}

function Test-UiBuildRequired([string]$root) {
    $dir = Join-Path $root 'src\ui\build'
    $dll = Join-Path $dir 'out\mm2r_ui.dll'
    $hasSdl = (Test-Path (Join-Path $dir '_deps\sdl3-build\SDL3.dll')) -or
              (Test-Path (Join-Path $dir '_deps\sdl3-build\Release\SDL3.dll'))
    return (-not (Test-UiExport $dll)) -or
           (-not $hasSdl) -or
           ((Get-UiSourceNewest $root) -gt (Get-Item $dll).LastWriteTime)
}
