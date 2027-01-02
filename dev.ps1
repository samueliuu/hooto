# Dev loop for someone running the installed user version daily.
# Stops the installed hooto (so global hooks never collide), builds and runs the source build
# with an isolated settings folder (hooto-dev) and isolated Run-key protection, then restarts the installed hooto on exit.
$ErrorActionPreference = 'Stop'
$repo = $PSScriptRoot
$env:DOTNET_CLI_HOME = "$repo/.local"
$env:NUGET_PACKAGES = "$repo/.local/packages"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$dotnet = "$repo/.local/dotnet/dotnet.exe"
if (!(Test-Path -LiteralPath $dotnet)) { $dotnet = 'dotnet' }

$managedRoot = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\hooto'
$installedExe = Join-Path $managedRoot 'current\hooto.exe'

Write-Host 'Stopping installed hooto (if running)...'
Get-Process -Name hooto -ErrorAction SilentlyContinue | Where-Object {
    $_.Path -and $_.Path.StartsWith($managedRoot, [StringComparison]::OrdinalIgnoreCase)
} | ForEach-Object {
    $_.CloseMainWindow() | Out-Null
    if (!$_.WaitForExit(5000)) { Stop-Process -Id $_.Id -Force }
}

$started = $null
try {
    & $dotnet build "$repo/src/hooto/hooto.csproj" -c Debug
    if ($LASTEXITCODE -ne 0) { throw 'Dev build failed' }
    $devExe = "$repo/src/hooto/bin/Debug/net10.0-windows/hooto.exe"
    Write-Host 'Starting dev hooto (isolated settings in hooto-dev; close its tray icon to return to installed hooto)...'
    $started = Start-Process -FilePath $devExe -WorkingDirectory (Split-Path $devExe) -PassThru
    $started.WaitForExit()
} finally {
    if ($started -and !$started.HasExited) { Stop-Process -Id $started.Id -Force -ErrorAction SilentlyContinue }
    if (Test-Path -LiteralPath $installedExe) {
        Write-Host 'Restarting installed hooto...'
        Start-Process -FilePath $installedExe -WorkingDirectory (Split-Path $installedExe)
    }
}
