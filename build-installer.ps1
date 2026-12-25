[CmdletBinding()]
param([string] $Version)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$root = $PSScriptRoot
$installer = Join-Path $root 'installer'
$assets = Join-Path $installer 'assets'
$out = Join-Path $root 'artifacts\installer'
$app = Join-Path $out 'app'

$version = if ($Version) { $Version.TrimStart('v') } else { ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1 }
if (-not $version) { throw 'No <Version> in Directory.Build.props' }

function Step([string] $text) { Write-Host "`n=== $text ===" -ForegroundColor Cyan }

Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $app | Out-Null

Step "Publishing Tempo $version (Native AOT)"
dotnet publish (Join-Path $root 'Tempo.Launcher\Tempo.Launcher.csproj') -c Release -r win-x64 --self-contained true --nologo `
	-p:PublishAot=true -p:DebugType=none -p:CopyOutputSymbolsToPublishDirectory=false -p:SatelliteResourceLanguages=en -p:TempoDev=false -p:Version=$version -o $app
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

Step 'Compiling installer'
$iscc = @(
	"${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
	"$env:ProgramFiles\Inno Setup 6\ISCC.exe",
	"$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $iscc) {
	Write-Host 'Inno Setup not found, installing via winget'
	winget install --id JRSoftware.InnoSetup -e --silent --accept-source-agreements --accept-package-agreements --scope user | Out-Null
	$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
	if (-not (Test-Path $iscc)) { throw 'Inno Setup install failed' }
}

$defines = @("/DVersion=$version", "/DSourceDir=$app", "/DOutputDir=$out", "/DAssetsDir=$assets", "/DCompressionThreads=$([Environment]::ProcessorCount)")

& $iscc /Q @defines (Join-Path $installer 'tempo.iss')
if ($LASTEXITCODE -ne 0) { throw 'ISCC failed' }

$setup = Get-ChildItem $out -Filter 'TempoSetup-*.exe' | Select-Object -First 1
Write-Host "`n$($setup.FullName) ($([math]::Round($setup.Length / 1MB, 1)) MB)" -ForegroundColor Green
