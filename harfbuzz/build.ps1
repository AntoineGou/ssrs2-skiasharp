# HarfBuzz's shaper and subsetter in one library for Windows (build.sh says what and why), with MSVC from the Visual
# Studio the runner carries: ./build.ps1 <harfbuzz-<version>.tar.xz> <x64|x86|arm64> <out folder>
param([string]$Tarball, [string]$Arch, [string]$Out)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
$work = Join-Path $env:RUNNER_TEMP ('hb-' + [guid]::NewGuid())
New-Item -ItemType Directory $work | Out-Null
tar -xf $Tarball -C $work
if ($LASTEXITCODE -ne 0) { throw 'tar failed' }
$src = (Get-ChildItem $work -Directory | Select-Object -First 1).FullName
foreach ($p in Get-ChildItem (Join-Path $PSScriptRoot '*.patch')) { git -C $src apply --whitespace=nowarn $p.FullName; if ($LASTEXITCODE -ne 0) { throw "patch $($p.Name)" } }
$core = Select-String -Path (Join-Path $src 'src/harfbuzz.cc') -Pattern '"([^"]*\.cc)"' -AllMatches | ForEach-Object { $_.Matches } | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
$sub = Select-String -Path (Join-Path $src 'src/harfbuzz-subset.cc') -Pattern '"([^"]*\.cc)"' -AllMatches | ForEach-Object { $_.Matches } | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
$only = $sub | Where-Object { $core -notcontains $_ } | ForEach-Object { "#include `"$_`"" }
Set-Content -Path (Join-Path $work 'subset-only.cc') -Value $only
# (the exports: exports.txt, the functions the HarfBuzzSharp binding calls, as the stock library exports them)
$def = Join-Path $work 'exports.def'
Set-Content -Path $def -Value (@('LIBRARY libHarfBuzzSharp', 'EXPORTS') + (Get-Content (Join-Path $PSScriptRoot 'exports.txt') | Where-Object { $_ }))
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -property installationPath
$vcArch = if ($Arch -eq 'x64') { 'x64' } elseif ($Arch -eq 'x86') { 'x64_x86' } else { 'x64_arm64' }
$cmd = "`"$vs\VC\Auxiliary\Build\vcvarsall.bat`" $vcArch && cl /nologo /O2 /std:c++17 /EHs-c- /GR- /MT /DNDEBUG /I`"$src\src`" /LD `"$src\src\harfbuzz.cc`" `"$work\subset-only.cc`" /Fe:`"$Out\libHarfBuzzSharp.dll`" /link /NOLOGO /DEF:`"$def`""
cmd /c $cmd
if ($LASTEXITCODE -ne 0) { throw 'build failed' }
Remove-Item -ErrorAction SilentlyContinue (Join-Path $Out 'libHarfBuzzSharp.exp'), (Join-Path $Out 'libHarfBuzzSharp.lib')
Copy-Item (Join-Path $src 'COPYING') (Join-Path $Out 'HarfBuzz-COPYING.txt')
Get-ChildItem $Out
