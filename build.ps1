# Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
# Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
# Builds the app into builds\v<version>\: ClaudeProfileManager.exe and two zips, -windows.zip and -mac.zip (the Mac
# app for Apple Silicon and Intel, built and ad-hoc signed on this PC with tools\rcodesign; skipped without it).
#
#   build.cmd             builds the next version (0.1 -> 0.2 ...)
#   build.cmd -Rebuild    builds the current version again into the same folder
#   build.cmd -Major      builds the next major version (1.4 -> 2.0)
#   add -Publish          (Task 27) also publishes the build as a GitHub release
#
# version.txt holds major.minor. A .0 version builds into builds\v<major> (1.0 -> builds\v1), others into
# builds\v<major.minor>. Uses the .NET 10 SDK in D:\dotnet (set CPM_DOTNET to use another dotnet.exe): the
# machine PATH on this PC still has an old .NET 5 dotnet.exe, which cannot build .NET 10 projects.
param([switch]$Rebuild, [switch]$Major, [switch]$Publish)
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSCommandPath
$verFile = Join-Path $root 'version.txt'
function Say([string]$text, [string]$color = 'Gray') { Write-Host $text -ForegroundColor $color }
function Fail([string]$text) { Say $text Red; exit 1 }

function Get-Sha256([string]$file) {
  $algo = [Security.Cryptography.SHA256]::Create()
  try {
    $stream = [IO.File]::OpenRead($file)
    try { return [BitConverter]::ToString($algo.ComputeHash($stream)).Replace('-', '') }
    finally { $stream.Dispose() }
  } finally { $algo.Dispose() }
}

# ---- tools and environment (this process only)
$dotnet = $env:CPM_DOTNET
if (-not $dotnet) { if (Test-Path -LiteralPath 'D:\dotnet\dotnet.exe') { $dotnet = 'D:\dotnet\dotnet.exe' } else { $dotnet = 'dotnet' } }
$env:MSBUILDDISABLENODEREUSE = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
if (-not $env:NUGET_PACKAGES -and (Test-Path -LiteralPath 'D:\nuget')) { $env:NUGET_PACKAGES = 'D:\nuget\packages' }

if ($Publish) { Fail 'Publishing comes with Task 27 of the plan; not available yet.' }

# ---- version (major.minor)
$lastMajor = 0; $lastMinor = 0
if (Test-Path -LiteralPath $verFile) {
  $parts = ([IO.File]::ReadAllText($verFile)).Trim().Split('.')
  [void][int]::TryParse($parts[0], [ref]$lastMajor)
  if ($parts.Length -gt 1) { [void][int]::TryParse($parts[1], [ref]$lastMinor) }
}
if ($Rebuild) { $vMajor = $lastMajor; $vMinor = $lastMinor }
elseif ($Major) { $vMajor = $lastMajor + 1; $vMinor = 0 }
else { $vMajor = $lastMajor; $vMinor = $lastMinor + 1 }
$ver = '{0}.{1}' -f $vMajor, $vMinor
if ($vMinor -eq 0) { $folderVer = "$vMajor" } else { $folderVer = $ver }
if (-not $Rebuild) { [IO.File]::WriteAllText($verFile, $ver) }

$out = Join-Path $root "builds\v$folderVer"
$exeName = 'ClaudeProfileManager.exe'
if (Get-Process -Name 'ClaudeProfileManager' -ErrorAction SilentlyContinue) { Fail 'Close Profile Manager for Claude first: a running exe cannot be replaced.' }

Say ("Building version {0} with {1}" -f $ver, $dotnet) Cyan
$logDir = Join-Path $root 'obj'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null

function Run([string]$what, [string[]]$arguments) {
  $log = Join-Path $logDir ($what + '.log')
  & $dotnet @arguments *> $log
  if ($LASTEXITCODE -ne 0) {
    Get-Content -LiteralPath $log | Select-String -Pattern 'error|Failed' | Select-Object -First 30 | ForEach-Object { Say $_.Line Red }
    Fail ("{0} failed (full log: {1})" -f $what, $log)
  }
  Say ("  {0}: ok" -f $what) Green
}

Run 'build' @('build', (Join-Path $root 'ClaudeProfileManager.sln'), '-c', 'Release', '-m:1')
Run 'test' @('test', (Join-Path $root 'tests\Cpm.Tests'), '-c', 'Release', '-m:1', '--no-build', '--filter', 'Heavy!=1')
$pub = Join-Path $logDir 'publish'
if (Test-Path -LiteralPath $pub) { Remove-Item -LiteralPath $pub -Recurse -Force }
Run 'publish' @('publish', (Join-Path $root 'src\Cpm.App'), '-c', 'Release', '-r', 'win-x64', '--self-contained', '-m:1',
  '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true',
  '-p:DebugType=none', '-o', $pub)

# ---- post-publish check: the published exe itself must answer, and carry the right version
$exe = Join-Path $pub $exeName
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('cpm-check-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $tmp | Out-Null
$listFile = Join-Path $tmp 'list.json'
$p = Start-Process -FilePath $exe -ArgumentList @('--sandbox', ('"{0}"' -f $tmp), '--list', '--json') -RedirectStandardOutput $listFile -Wait -PassThru -WindowStyle Hidden
if ($p.ExitCode -ne 0) { Fail ("Post-publish check: --list --json exited with {0}" -f $p.ExitCode) }
try { $null = [IO.File]::ReadAllText($listFile) | ConvertFrom-Json } catch { Fail ('Post-publish check: --list --json did not print JSON: ' + $_.Exception.Message) }
$productVersion = (Get-Item -LiteralPath $exe).VersionInfo.ProductVersion
if ($productVersion -ne $ver) { Fail ("Post-publish check: the exe says version '{0}', version.txt says '{1}'" -f $productVersion, $ver) }
Remove-Item -LiteralPath $tmp -Recurse -Force
Say '  post-publish check: ok' Green

# ---- copy and zip
New-Item -ItemType Directory -Force -Path $out | Out-Null
Copy-Item -LiteralPath $exe -Destination (Join-Path $out $exeName) -Force
$docs = Join-Path $out 'Docs'
$packages = Join-Path $out 'Packages'
New-Item -ItemType Directory -Force -Path $docs,$packages | Out-Null
$guides = Get-ChildItem -LiteralPath (Join-Path $root 'src\Cpm.App\ReadMe') -Filter 'README*.txt' -File
foreach ($guide in $guides) { Copy-Item -LiteralPath $guide.FullName -Destination (Join-Path $docs $guide.Name) -Force }
foreach ($name in 'LICENSE','NOTICE') { Copy-Item -LiteralPath (Join-Path $root $name) -Destination (Join-Path $docs ($name + '.txt')) -Force }
$zip = Join-Path $packages ("ClaudeProfileManager-v{0}-windows.zip" -f $ver)
Compress-Archive -LiteralPath @((Join-Path $out $exeName), $docs) -DestinationPath $zip -Force
Say '  windows zip: ok' Green

# ---- the Mac app (preview), built and ad-hoc signed on this PC: no Mac and no GitHub Actions needed.
# Two apps in one zip: Apple Silicon (osx-arm64) and Intel (osx-x64). Each is a .app bundle with the self-contained
# publish output in Contents/MacOS, Info.plist and app.icns; rcodesign (tools\rcodesign, see DEVELOPING.md) signs it
# ad-hoc as the very last change, and the app's --make-mac-zip keeps the Unix file modes in the zip.
function RunExe([string]$what, [string[]]$arguments) {
  # the app is a GUI program: Start-Process -Wait, or PowerShell would not wait for it
  $p = Start-Process -FilePath $exe -ArgumentList $arguments -Wait -PassThru -WindowStyle Hidden
  if ($p.ExitCode -ne 0) { Fail ("{0} failed with exit code {1}" -f $what, $p.ExitCode) }
}
# rcodesign reports its progress on stderr, which Windows PowerShell turns into a terminating error under
# ErrorActionPreference Stop: the exit code decides here, the output goes to the log.
function RunTool([string]$what, [string]$tool, [string[]]$arguments, [string]$log) {
  $ErrorActionPreference = 'Continue'
  & $tool @arguments *>> $log
  if ($LASTEXITCODE -ne 0) { Get-Content -LiteralPath $log -Tail 15 | ForEach-Object { Say $_ Red }; Fail ("mac: {0} failed (log: {1})" -f $what, $log) }
}
$macZip = Join-Path $packages ("ClaudeProfileManager-v{0}-mac.zip" -f $ver)
$rcodesign = Get-ChildItem -LiteralPath (Join-Path $root 'tools\rcodesign') -Recurse -Filter 'rcodesign.exe' -File -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $rcodesign) {
  Say '  mac: skipped - tools\rcodesign\...\rcodesign.exe is missing, so the Mac app cannot be signed (see DEVELOPING.md).' Yellow
  $macZip = $null
} else {
  $mac = Join-Path $logDir 'mac'
  if (Test-Path -LiteralPath $mac) { Remove-Item -LiteralPath $mac -Recurse -Force }
  $stage = Join-Path $mac ("ClaudeProfileManager-v{0}-mac" -f $ver)
  New-Item -ItemType Directory -Force -Path $stage | Out-Null
  RunExe 'make-icon' @('--make-icon', ('"{0}"' -f (Join-Path $mac 'icon')))
  $plist = ([IO.File]::ReadAllText((Join-Path $root 'build\mac\Info.plist'))).Replace('{VERSION}', $ver)
  foreach ($arch in @(@{ Rid = 'osx-arm64'; App = 'Profile Manager for Claude.app' }, @{ Rid = 'osx-x64'; App = 'Profile Manager for Claude (Intel).app' })) {
    $pubMac = Join-Path $mac $arch.Rid
    # One single-file executable: Contents/MacOS then holds only code, as Apple's bundle rules expect (a normal
    # publish puts hundreds of managed .dll files and resource folders there, which the signing cannot seal).
    Run ('publish-' + $arch.Rid) @('publish', (Join-Path $root 'src\Cpm.App'), '-c', 'Release', '-r', $arch.Rid, '--self-contained', '-m:1',
      '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:DebugType=none', '-o', $pubMac)
    $contents = Join-Path (Join-Path $stage $arch.App) 'Contents'
    $macos = Join-Path $contents 'MacOS'
    $resources = Join-Path $contents 'Resources'
    New-Item -ItemType Directory -Force -Path $macos, $resources | Out-Null
    Copy-Item -Path (Join-Path $pubMac '*') -Destination $macos -Recurse -Force
    if (-not (Test-Path -LiteralPath (Join-Path $macos 'ClaudeProfileManager'))) { Fail ('mac: the publish has no ClaudeProfileManager executable for ' + $arch.Rid) }
    Copy-Item -LiteralPath (Join-Path $mac 'icon\app.icns') -Destination (Join-Path $resources 'app.icns') -Force
    [IO.File]::WriteAllText((Join-Path $contents 'Info.plist'), $plist, (New-Object Text.UTF8Encoding $false))
    $signLog = Join-Path $logDir ('sign-' + $arch.Rid + '.log')
    if (Test-Path -LiteralPath $signLog) { Remove-Item -LiteralPath $signLog -Force }
    RunTool ('signing ' + $arch.Rid) $rcodesign.FullName @('sign', (Join-Path $stage $arch.App)) $signLog
    # rcodesign's own "verify" is marked buggy and rejects every ad-hoc signature; read the signature back instead.
    $infoLog = Join-Path $logDir ('signature-' + $arch.Rid + '.txt')
    if (Test-Path -LiteralPath $infoLog) { Remove-Item -LiteralPath $infoLog -Force }
    RunTool ('reading the signature of ' + $arch.Rid) $rcodesign.FullName @('print-signature-info', (Join-Path $macos 'ClaudeProfileManager')) $infoLog
    $info = [IO.File]::ReadAllText($infoLog)
    # ad-hoc, our bundle id, and the bundle seal: the hashes of Info.plist and of _CodeSignature/CodeResources
    foreach ($must in @('CodeSignatureFlags(ADHOC)', 'identifier: com.philipdroubi.profilemanagerforclaude', "'Info (1): ", "'Resources (3): ")) {
      if (-not $info.Contains($must)) { Fail ("mac: the signature of {0} lacks '{1}' (see {2})" -f $arch.Rid, $must, $infoLog) }
    }
    Say ("  mac {0}: built and signed" -f $arch.Rid) Green
  }
  Copy-Item -LiteralPath $docs -Destination (Join-Path $stage 'Docs') -Recurse
  RunExe 'make-mac-zip' @('--make-mac-zip', ('"{0}"' -f $stage))
  Move-Item -LiteralPath ($stage + '.zip') -Destination $macZip -Force
  Say '  mac zip: ok' Green
}

# Migrate only the named outputs from an earlier flat build of this version.
foreach ($name in @($guides.Name) + @('LICENSE.txt','NOTICE.txt')) {
  $old = Join-Path $out $name
  if ((Test-Path -LiteralPath $old -PathType Leaf) -and
      (Get-Sha256 $old) -eq (Get-Sha256 (Join-Path $docs $name))) {
    Remove-Item -LiteralPath $old
  }
}
foreach ($built in @($zip,$macZip)) {
  if ($built) {
    $old = Join-Path $out ([IO.Path]::GetFileName($built))
    if (Test-Path -LiteralPath $old -PathType Leaf) { Remove-Item -LiteralPath $old }
  }
}

$hash = Get-Sha256 (Join-Path $out $exeName)
Say ''
Say ("Done: {0}" -f $out) Green
Say ("  exe {0:N1} MB, windows zip {1:N1} MB" -f ((Get-Item (Join-Path $out $exeName)).Length / 1MB), ((Get-Item $zip).Length / 1MB))
if ($macZip) { Say ("  mac zip {0:N1} MB (Apple Silicon and Intel)" -f ((Get-Item $macZip).Length / 1MB)) }
Say ("  SHA256 {0}: {1}" -f $exeName, $hash)
& $dotnet build-server shutdown *> $null
