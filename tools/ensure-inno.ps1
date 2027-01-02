# Ensures the pinned Inno Setup 6.4.3 compiler is available locally in .local/tools/inno.
# Non-interactive, per-user extraction-style install into .local (never writes system files or Program Files).
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$version = '6.4.3'
$expectedHash = 'f3c42116542c4cc57263c5ba6c4feabfc49fe771f2f98a79d2f7628b8762723b'
$toolsDir = Join-Path $repoRoot '.local\tools'
$dest = Join-Path $toolsDir 'inno'
$iscc = Join-Path $dest 'ISCC.exe'

function Test-Iscc {
    if (!(Test-Path -LiteralPath $iscc)) { return $false }
    $hash = (Get-FileHash -LiteralPath $iscc -Algorithm SHA256).Hash
    return $hash -eq '8A430B74FD1ECEF5651F514A62B5341B0C65E1A53FFE5BA33CC26CF57E67029F'
}

if (Test-Iscc) {
    Write-Output $iscc
    exit 0
}

New-Item -ItemType Directory -Path $toolsDir -Force | Out-Null
$installer = Join-Path $toolsDir "innosetup-$version.exe"
if (!(Test-Path -LiteralPath $installer)) {
    Invoke-WebRequest -Uri "https://github.com/jrsoftware/issrc/releases/download/is-6_4_3/innosetup-$version.exe" -OutFile $installer -UseBasicParsing -TimeoutSec 120
}
$hash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
if ($hash -ne $expectedHash.ToLowerInvariant()) {
    throw "Inno Setup installer hash mismatch: expected $expectedHash, got $hash"
}

$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $installer
$psi.UseShellExecute = $false
$psi.Arguments = ('/DIR="{0}" /CURRENTUSER /NOICONS /SP- /SILENT /NORESTART' -f $dest)
$proc = [Diagnostics.Process]::Start($psi)
if (!$proc.WaitForExit(120000)) { $proc.Kill(); throw 'Inno Setup setup timed out' }
if ($proc.ExitCode -ne 0) { throw "Inno Setup setup failed with exit code $($proc.ExitCode)" }

# Remove the tool's own uninstall registration so nothing pollutes Apps & Features.
$uninstallRoot = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall'
Get-ChildItem -LiteralPath $uninstallRoot -ErrorAction SilentlyContinue | ForEach-Object {
    $props = Get-ItemProperty -LiteralPath $_.PSPath -ErrorAction SilentlyContinue
    if ($props.UninstallString -and $props.UninstallString.Contains($dest)) {
        Remove-Item -LiteralPath $_.PSPath -Force -ErrorAction SilentlyContinue
    }
}
if (Test-Path -LiteralPath "$dest\unins000.exe") {
    Move-Item -LiteralPath "$dest\unins000.exe" -Destination (Join-Path $toolsDir 'inno-tool-unins000.bak') -Force
}
if (Test-Path -LiteralPath "$dest\unins000.dat") {
    Move-Item -LiteralPath "$dest\unins000.dat" -Destination (Join-Path $toolsDir 'inno-tool-unins000.bak.dat') -Force
}

if (!(Test-Iscc)) { throw "ISCC.exe is not usable after setup at $iscc" }
Write-Output $iscc
