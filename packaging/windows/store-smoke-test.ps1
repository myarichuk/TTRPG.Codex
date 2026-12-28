# Installs an .msix made by store-package.ps1, starts it from the Start menu entry, and checks that the app comes up, keeps its data
# outside the package, and leaves it there when it is uninstalled. For a CI machine: it trusts a throwaway certificate, and it stops if
# this account already has Codex data.
#   pwsh packaging/windows/store-smoke-test.ps1 dist/codex.msix
param([Parameter(Mandatory = $true)][string]$Package)
$ErrorActionPreference = 'Stop'
$usual = Join-Path $env:LOCALAPPDATA 'TTRPG.Codex'
$store = Join-Path $env:USERPROFILE 'TTRPG.Codex Data'
if ((Test-Path $usual) -or (Test-Path $store)) { throw 'This account has Codex data already; run this on a clean machine' }

$signed = Join-Path ([IO.Path]::GetTempPath()) 'codex-store-smoke.msix'
Copy-Item $Package $signed -Force
$zip = [IO.Compression.ZipFile]::OpenRead($signed)
try { [xml]$manifest = [IO.StreamReader]::new($zip.GetEntry('AppxManifest.xml').Open()).ReadToEnd() } finally { $zip.Dispose() }
$identity = $manifest.Package.Identity
$certificate = New-SelfSignedCertificate -Type Custom -Subject $identity.Publisher -KeyUsage DigitalSignature -FriendlyName 'Codex smoke test' `
    -CertStoreLocation Cert:\CurrentUser\My -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
Export-Certificate -Cert $certificate -FilePath "$signed.cer" | Out-Null
Import-Certificate -FilePath "$signed.cer" -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null
$signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\signtool.exe" | Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1
& $signtool.FullName sign /fd SHA256 /sha1 $certificate.Thumbprint $signed
if ($LASTEXITCODE -ne 0) { throw 'signtool failed' }

# With both folders there, only a copy that knows it came from the Store opens the second one (LauncherPaths.WindowsDataHome).
New-Item -ItemType Directory $usual, $store | Out-Null
'{"WelcomeShown":true,"OpenBrowserOnStart":false}' | Set-Content "$store\launcher.json"

Add-AppxPackage $signed
$installed = Get-AppxPackage $identity.Name
try {
    Start-Process explorer.exe "shell:AppsFolder\$($installed.PackageFamilyName)!App"
    $up = $false
    for ($i = 1; $i -le 120 -and -not $up; $i++) {
        try { Invoke-WebRequest http://localhost:5080/login -UseBasicParsing -TimeoutSec 5 | Out-Null; $up = $true; Write-Host "Server responded to /login after ${i}s" }
        catch { Start-Sleep 1 }
    }
    if (-not $up) {
        Get-ChildItem $store -Recurse -File -Filter *.log | ForEach-Object { Write-Host "== $($_.FullName)"; Get-Content $_.FullName -Tail 40 }
        throw 'The server never responded to /login'
    }
    Start-Sleep 5
    if (-not (Get-NetFirewallApplicationFilter | Where-Object { $_.Program -like "$($installed.InstallLocation)*dotnet.exe" })) { Write-Warning 'No firewall rule found for the server' }
} finally {
    # Only this package's own programs.
    Get-Process ttrpg-codex-tray, dotnet -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$($installed.InstallLocation)*" } | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep 3
    Remove-AppxPackage $installed.PackageFullName
}

if (Get-AppxPackage $identity.Name) { throw 'The package is still installed' }
if (-not (Get-ChildItem "$store\RavenData" -Recurse -File -ErrorAction SilentlyContinue)) { throw "No campaigns left in $store after uninstalling" }
if (Get-ChildItem $usual -Recurse -File) { throw "The Store copy wrote to $usual" }
Write-Host 'Store package smoke test passed'
