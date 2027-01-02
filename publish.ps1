[CmdletBinding()]
param(
    [string]$OutputRoot = "$PSScriptRoot/dist",
    [string]$Version = '',
    [switch]$SkipVersionCheck
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_HOME = "$PSScriptRoot/.local"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$dotnet = "$PSScriptRoot/.local/dotnet/dotnet.exe"
if (!(Test-Path -LiteralPath $dotnet)) { $dotnet = 'dotnet' }
if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = ([xml](Get-Content -Raw src/hooto/hooto.csproj)).Project.PropertyGroup.Version
}
if ($Version -notmatch '^0\.1\.[1-9][0-9]*$') { throw 'Expected version 0.1.N in hooto.csproj or -Version' }
$OutputRoot = [IO.Path]::GetFullPath($OutputRoot)
$installerName = "hooto-setup-v$Version-win-x64.exe"
$installerArchive = Join-Path $OutputRoot $installerName
$installerSha = "$installerArchive.sha256"
$installerSig = "$installerArchive.sig"
if ((Test-Path -LiteralPath $installerArchive) -or (Test-Path -LiteralPath $installerSha) -or (Test-Path -LiteralPath $installerSig)) {
    throw "Output exists for $Version in $OutputRoot. Increment the last number in hooto.csproj for a new release."
}
$previous = @(
    if (!$SkipVersionCheck -and (Test-Path .git)) {
        $changes = git log --first-parent -n 2 --format= -p -G '<Version>0[.]1[.]' -- src/hooto/hooto.csproj
        if ($LASTEXITCODE) { throw 'Cannot read version history' }
        foreach ($line in $changes) {
            if ($line -match '^\+\s*<Version>(0\.1\.([0-9]+))</Version>' -and $Matches[1] -ne $Version) {
                [int]$Matches[2]
                break
            }
        }
    }
    if (Test-Path -LiteralPath $OutputRoot) {
        Get-ChildItem -LiteralPath $OutputRoot -File -Filter 'hooto-setup-v0.1.*-win-x64.exe' |
            ForEach-Object { if ($_.Name -match '^hooto-setup-v0\.1\.([0-9]+)-win-x64\.exe$') { [int]$Matches[1] } }
        Get-ChildItem -LiteralPath $OutputRoot -File -Filter 'hooto-v0.1.*-win-x64.zip' |
            ForEach-Object { if ($_.Name -match '^hooto-v0\.1\.([0-9]+)-win-x64\.zip$') { [int]$Matches[1] } }
    }
)
$last = if ($SkipVersionCheck) { $null } else { ($previous | Measure-Object -Maximum).Maximum }
if (!$SkipVersionCheck -and $null -ne $last -and ([version]$Version).Build -ne $last + 1) {
    throw "Expected version 0.1.$($last + 1) after 0.1.$last."
}
$staging = Join-Path $PSScriptRoot ".local/publish-$([guid]::NewGuid())"
$destination = Join-Path $staging 'hooto'
try {
    & $dotnet publish src/hooto/hooto.csproj --no-restore -m:1 -p:UseSharedCompilation=false -c Release -r win-x64 --self-contained true -p:Version=$Version -p:DebugType=None -p:DebugSymbols=false -p:IncludeSourceRevisionInInformationalVersion=false -o $destination
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
    foreach ($item in 'hooto.exe','onnxruntime.dll','coreclr.dll','System.Windows.Forms.dll','NAudio.Wasapi.dll','msvcp140.dll','msvcp140_1.dll','vcruntime140.dll','vcruntime140_1.dll','Audio/Models/silero_vad.onnx','Audio/Models/Silero.LICENSE','Tray/Sounds/Ready.wav','Tray/Sounds/Closed.wav','Tray/Sounds/Fault.wav') {
        if (!(Test-Path -LiteralPath "$destination/$item")) { throw "Missing $item" }
    }
    $notices = New-Item -ItemType Directory -Path "$destination/Licenses" -Force
    $assets = Get-Content src/hooto/obj/project.assets.json -Raw | ConvertFrom-Json
    $runtime = ($assets.project.frameworks.'net10.0-windows'.downloadDependencies |
        Where-Object name -eq 'Microsoft.NETCore.App.Runtime.win-x64').version.Split(',')[0].TrimStart('[')
    $ort = (Get-Content src/hooto/packages.lock.json -Raw | ConvertFrom-Json).dependencies.'net10.0-windows7.0'.'Microsoft.ML.OnnxRuntime'.resolved
    $packages = $assets.packageFolders.PSObject.Properties.Name | Select-Object -First 1
    $thirdParty = Get-Content "$PSScriptRoot/THIRD_PARTY.md" -Raw -Encoding utf8
    $thirdParty = $thirdParty.Replace('./src/hooto/Audio/Models/Silero.LICENSE', '../Audio/Models/Silero.LICENSE')
    $thirdParty = $thirdParty.Replace('./src/hooto/Audio/NAudio.LICENSE', './NAudio.txt')
    $thirdParty = $thirdParty.Replace('./src/hooto/Runtime/VC/VC.LICENSE', './VC_Redist.txt')
    Set-Content -LiteralPath "$notices/THIRD_PARTY.md" -Value $thirdParty.TrimEnd() -Encoding utf8
    Copy-Item "$PSScriptRoot/LICENSE" "$notices/hooto.txt"
    Copy-Item "$packages/microsoft.netcore.app.runtime.win-x64/$runtime/LICENSE.TXT" "$notices/DotNet.txt"
    Copy-Item "$packages/microsoft.netcore.app.runtime.win-x64/$runtime/THIRD-PARTY-NOTICES.TXT" "$notices/DotNet_Notices.txt"
    Copy-Item "$packages/microsoft.windowsdesktop.app.runtime.win-x64/$runtime/LICENSE" "$notices/WindowsDesktop.txt"
    Copy-Item "$packages/microsoft.ml.onnxruntime/$ort/LICENSE" "$notices/OnnxRuntime.txt"
    Copy-Item "$packages/microsoft.ml.onnxruntime/$ort/ThirdPartyNotices.txt" "$notices/OnnxRuntime_Notices.txt"
    Copy-Item "src/hooto/Audio/NAudio.LICENSE" "$notices/NAudio.txt"
    Copy-Item "src/hooto/Runtime/VC/VC.LICENSE" "$notices/VC_Redist.txt"

    $iscc = & "$PSScriptRoot/tools/ensure-inno.ps1" | Select-Object -Last 1
    $env:HOOTO_PUBLISH_DIR = $destination
    $env:HOOTO_APP_VERSION = $Version
    $env:HOOTO_OUTPUT_DIR = $staging
    try {
        & $iscc /Q "$PSScriptRoot/packaging/windows/hooto.iss"
        if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath (Join-Path $staging $installerName))) { throw 'Installer build failed' }
    } finally {
        Remove-Item Env:HOOTO_PUBLISH_DIR, Env:HOOTO_APP_VERSION, Env:HOOTO_OUTPUT_DIR -ErrorAction SilentlyContinue
    }

    $builtInstaller = Join-Path $staging $installerName
    $hash = (Get-FileHash -LiteralPath $builtInstaller -Algorithm SHA256).Hash.ToLowerInvariant()
    $builtSha = Join-Path $staging "$installerName.sha256"
    Set-Content -LiteralPath $builtSha -Value "$hash  $installerName" -Encoding ascii

    $keyPath = "$PSScriptRoot/.local/hooto-release-key.dpapi"
    $builtSig = Join-Path $staging "$installerName.sig"
    if (Test-Path -LiteralPath $keyPath) {
        $secret = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($keyPath), $null, 'CurrentUser')
        $key = [Security.Cryptography.ECDsa]::Create()
        try {
            $read = 0
            $key.ImportPkcs8PrivateKey($secret, [ref]$read)
            $public = [Convert]::ToBase64String($key.ExportSubjectPublicKeyInfo())
            if (!(Get-Content -Raw src/hooto/Updates/Releases.cs).Contains('PublicKey = "' + $public + '"')) {
                throw 'Signing key does not match the hooto update key.'
            }
            [IO.File]::WriteAllBytes($builtSig, $key.SignHash([Convert]::FromHexString($hash)))
        } finally {
            [Array]::Clear($secret)
            $key.Dispose()
        }
    } else {
        Write-Warning 'Unsigned local build. Do not publish this installer as an automatic update.'
    }

    [IO.Directory]::CreateDirectory($OutputRoot) | Out-Null
    [IO.File]::Move($builtInstaller, $installerArchive)
    [IO.File]::Move($builtSha, $installerSha)
    if (Test-Path -LiteralPath $builtSig) { [IO.File]::Move($builtSig, $installerSig) }
} finally {
    if (Test-Path -LiteralPath $staging) {
        [IO.Directory]::Delete($staging, $true)
    }
}
Get-FileHash -LiteralPath $installerArchive -Algorithm SHA256
