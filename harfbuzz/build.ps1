# HarfBuzz's shaper and subsetter in one library for Windows (build.sh says what and why), with MSVC from the Visual
# Studio the runner carries: ./build.ps1 <source folder> <x64|x86|arm64> <out folder>
# The source folder: the release's harfbuzz-<version> folder, at least its src/ and COPYING, extracted beforehand (the
# workflow's bash step: System32's tar never got through the .tar.xz on windows-2022).
# Each step says what it runs and what it produced. No repository is needed: the patches are one-line replacements,
# applied here (each line found exactly once, or the build stops).
param([string]$Source, [string]$Arch, [string]$Out)
$ErrorActionPreference = 'Stop'
function Step([string]$what) { Write-Host "== $(Get-Date -Format HH:mm:ss) $what" }

New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
$Source = (Resolve-Path $Source).Path
$work = Join-Path $env:RUNNER_TEMP ('hb-' + [guid]::NewGuid())
New-Item -ItemType Directory $work | Out-Null

$src = Join-Path $work 'harfbuzz'
Step "copy $Source's src and COPYING into $src"
New-Item -ItemType Directory $src | Out-Null
Copy-Item -Recurse (Join-Path $Source 'src') $src
Copy-Item (Join-Path $Source 'COPYING') $src
Step "sources: $src, $((Get-ChildItem $src -Recurse -File).Count) files"

foreach ($p in Get-ChildItem (Join-Path $PSScriptRoot '*.patch')) {
  Step "apply $($p.Name)"
  $lines = Get-Content $p.FullName
  $file = $null; $minus = $null
  foreach ($l in $lines) {
    if ($l.StartsWith('+++ ')) { $file = Join-Path $src ($l.Substring(4).Trim() -replace '^b/', ''); continue }
    if ($l.StartsWith('--- ') -or $l.StartsWith('@@')) { continue }
    if ($l.StartsWith('-')) { $minus = $l.Substring(1); continue }
    if ($l.StartsWith('+') -and $null -ne $minus) {
      $plus = $l.Substring(1)
      $text = [IO.File]::ReadAllText($file)
      $count = ([regex]::Matches($text, [regex]::Escape($minus))).Count
      if ($count -ne 1) { throw "$($p.Name): the line to replace is found $count times in $file, not once: $minus" }
      [IO.File]::WriteAllText($file, $text.Replace($minus, $plus))
      Write-Host "   $file`: one line replaced"
      $minus = $null
    }
  }
}

Step 'list the subsetter sources harfbuzz.cc does not hold'
$core = Select-String -Path (Join-Path $src 'src/harfbuzz.cc') -Pattern '"([^"]*\.cc)"' -AllMatches | ForEach-Object { $_.Matches } | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
$sub = Select-String -Path (Join-Path $src 'src/harfbuzz-subset.cc') -Pattern '"([^"]*\.cc)"' -AllMatches | ForEach-Object { $_.Matches } | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
$only = $sub | Where-Object { $core -notcontains $_ } | ForEach-Object { "#include `"$_`"" }
Set-Content -Path (Join-Path $work 'subset-only.cc') -Value $only
Write-Host "   $($only.Count) sources"

# (the exports: exports.txt, the functions the HarfBuzzSharp binding calls, as the stock library exports them)
$def = Join-Path $work 'exports.def'
Set-Content -Path $def -Value (@('LIBRARY libHarfBuzzSharp', 'EXPORTS') + (Get-Content (Join-Path $PSScriptRoot 'exports.txt') | Where-Object { $_ }))

Step 'find Visual Studio'
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -property installationPath
Write-Host "   $vs"
$vcArch = if ($Arch -eq 'x64') { 'x64' } elseif ($Arch -eq 'x86') { 'x64_x86' } else { 'x64_arm64' }

# (cl's arguments in a response file, run from a batch file: no quoting through cmd's command line)
$rsp = Join-Path $work 'cl.rsp'
Set-Content -Path $rsp -Value @(
  '/nologo', '/O2', '/bigobj', '/std:c++17', '/EHs-c-', '/GR-', '/MT', '/DNDEBUG', "/I`"$src\src`"", '/LD',
  "`"$src\src\harfbuzz.cc`"", "`"$work\subset-only.cc`"", "/Fe:`"$Out\libHarfBuzzSharp.dll`"", "/Fo:`"$work\\`"")
# (the linker's options on cl's command line after the response file: with an argument a line, cl handed nothing after
# a /link line to the linker, "ignoring unknown option '/NOLOGO'", and the library was linked without the .def, exporting
# nothing; then its exports listed by dumpbin, in the same environment)
$dll = Join-Path $Out 'libHarfBuzzSharp.dll'
$listed = Join-Path $work 'exports.out'
$bat = Join-Path $work 'build.cmd'
Set-Content -Path $bat -Encoding ascii -Value @(
  '@echo off',
  "call `"$vs\VC\Auxiliary\Build\vcvarsall.bat`" $vcArch || exit /b 1",
  "cl @`"$rsp`" /link /NOLOGO /DEF:`"$def`" || exit /b 1",
  "dumpbin /nologo /exports `"$dll`" > `"$listed`" || exit /b 1")
Step "compile for $Arch ($vcArch): cl @$rsp /link /NOLOGO /DEF:$def"
Get-Content $rsp | ForEach-Object { Write-Host "   $_" }
& cmd.exe /d /c $bat
if ($LASTEXITCODE -ne 0) { throw "build failed ($LASTEXITCODE)" }

Step 'check the exports against exports.txt'
$wanted = Get-Content (Join-Path $PSScriptRoot 'exports.txt') | Where-Object { $_ } | Sort-Object -Unique
$made = Get-Content $listed | ForEach-Object { if ($_ -match '^\s+\d+\s+[0-9A-F]+\s+[0-9A-F]{8}\s+(\S+)') { $Matches[1] } } | Sort-Object -Unique
Write-Host "   $($made.Count) exported, $($wanted.Count) in exports.txt"
$missing = $wanted | Where-Object { $made -notcontains $_ }
$extra = $made | Where-Object { $wanted -notcontains $_ }
if ($missing -or $extra) { throw "exports differ: $(@($missing).Count) missing ($(@($missing)[0..4] -join ', ')), $(@($extra).Count) more ($(@($extra)[0..4] -join ', '))" }

Remove-Item -ErrorAction SilentlyContinue (Join-Path $Out 'libHarfBuzzSharp.exp'), (Join-Path $Out 'libHarfBuzzSharp.lib')
Copy-Item (Join-Path $src 'COPYING') (Join-Path $Out 'HarfBuzz-COPYING.txt')
Step 'produced'
Get-ChildItem $Out | ForEach-Object { Write-Host "   $($_.Name) $($_.Length)" }
