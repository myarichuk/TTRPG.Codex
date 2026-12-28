# Packs a built Windows app folder (packaging/package.ps1) as an .msix for the Microsoft Store, see docs/MICROSOFT_STORE.md.
# The package is not signed: the Store does that. Needs the Windows SDK.
#
#   pwsh packaging/windows/store-package.ps1 -App dist/win-x64/app -Version 1.4.0 -Out dist/codex.msix `
#       -IdentityName 12345Name.TTRPG.Codex -Publisher 'CN=...' -PublisherName 'Name'
param(
    [Parameter(Mandatory = $true)][string]$App,
    [Parameter(Mandatory = $true)][string]$Version,
    [Parameter(Mandatory = $true)][string]$Out,
    # The next three are given by Partner Center, on the app's "Product identity" page.
    [Parameter(Mandatory = $true)][string]$IdentityName,
    [Parameter(Mandatory = $true)][string]$Publisher,
    [Parameter(Mandatory = $true)][string]$PublisherName
)

$ErrorActionPreference = 'Stop'
# The Store wants four numbers, the first one not 0 and the last one 0.
if ($Version -notmatch '^[1-9]\d*\.\d+\.\d+$') { throw "The Store takes versions such as 1.4.0, not '$Version'" }
$App = (Resolve-Path $App).Path
$Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
New-Item -ItemType Directory -Force (Split-Path $Out) | Out-Null
$sdk = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\makeappx.exe" -ErrorAction SilentlyContinue |
    Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1
if (-not $sdk) { throw 'makeappx.exe not found: install the Windows SDK' }
$sdk = $sdk.DirectoryName

$stage = Join-Path ([IO.Path]::GetTempPath()) ('codex-store-' + [Guid]::NewGuid())
New-Item -ItemType Directory "$stage/files/Assets" | Out-Null
try {
    Copy-Item "$PSScriptRoot/store/*.png" "$stage/files/Assets"
    $xml = { param($text) [Security.SecurityElement]::Escape($text) }
    @"
<?xml version="1.0" encoding="utf-8"?>
<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10" xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
  xmlns:desktop2="http://schemas.microsoft.com/appx/manifest/desktop/windows10/2"
  xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities" IgnorableNamespaces="uap desktop2 rescap">
  <Identity Name="$(& $xml $IdentityName)" Publisher="$(& $xml $Publisher)" Version="$Version.0" ProcessorArchitecture="x64"/>
  <Properties><DisplayName>TTRPG.Codex</DisplayName><PublisherDisplayName>$(& $xml $PublisherName)</PublisherDisplayName><Logo>Assets\StoreLogo.png</Logo></Properties>
  <Dependencies><TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19041.0" MaxVersionTested="10.0.26100.0"/></Dependencies>
  <Resources><Resource Language="en-us"/><Resource Language="he"/><Resource Language="ru"/></Resources>
  <Applications>
    <Application Id="App" Executable="launcher\ttrpg-codex-tray.exe" EntryPoint="Windows.FullTrustApplication">
      <uap:VisualElements DisplayName="TTRPG.Codex" Description="A companion for running tabletop role-playing campaigns" BackgroundColor="transparent" Square150x150Logo="Assets\Square150x150Logo.png" Square44x44Logo="Assets\Square44x44Logo.png"/>
    </Application>
  </Applications>
  <Extensions>
    <!-- Lets the players' devices reach the server. It listens to the network only after the GM turns that on. "all", because Windows
         often calls home Wi-Fi a public network. -->
    <desktop2:Extension Category="windows.firewallRules">
      <desktop2:FirewallRules Executable="runtime\dotnet.exe"><desktop2:Rule Direction="in" IPProtocol="TCP" Profile="all"/></desktop2:FirewallRules>
    </desktop2:Extension>
  </Extensions>
  <Capabilities><rescap:Capability Name="runFullTrust"/></Capabilities>
</Package>
"@ | Set-Content "$stage/files/AppxManifest.xml" -Encoding utf8

    function Invoke-Sdk([string]$tool) {
        $log = & "$sdk\$tool.exe" @args 2>&1
        if ($LASTEXITCODE -ne 0) { $log | Select-Object -Last 20 | Out-Host; throw "$tool failed" }
    }
    # resources.pri lets Windows choose among the icon's sizes.
    Invoke-Sdk makepri createconfig /cf "$stage/pri.xml" /dq en-US /o
    [xml]$config = Get-Content "$stage/pri.xml"
    $split = $config.resources.SelectSingleNode('packaging') # one file for all sizes, not one for each
    if ($split) { $config.resources.RemoveChild($split) | Out-Null; $config.Save("$stage/pri.xml") }
    Invoke-Sdk makepri new /pr "$stage/files" /cf "$stage/pri.xml" /mn "$stage/files/AppxManifest.xml" /of "$stage/files/resources.pri" /o

    # A list of files, so nothing is copied and the app folder stays as it was. The terminal launcher is left out: the Start menu can't open it.
    $lines = foreach ($root in $App, "$stage\files") {
        Get-ChildItem $root -Recurse -File -Force | ForEach-Object { [IO.Path]::GetRelativePath($root, $_.FullName) } |
            Where-Object { $_ -ne 'TTRPG.Codex.cmd' } | ForEach-Object { "`"$(Join-Path $root $_)`" `"$_`"" }
    }
    @('[Files]') + $lines | Set-Content "$stage/map.txt" -Encoding utf8
    Invoke-Sdk makeappx pack /o /f "$stage/map.txt" /p $Out
} finally {
    Remove-Item -Recurse -Force $stage
}
Write-Host "==> Packed $Out ($([math]::Round((Get-Item $Out).Length / 1MB)) MB)"
