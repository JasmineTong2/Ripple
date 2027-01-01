# Builds the installer: .\pack.ps1  ->  releases\Ripple-Setup-<version>.exe
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
function Invoke-Checked { & $args[0] $args[1..($args.Count - 1)]; if ($LASTEXITCODE) { throw "$($args[0]) failed" } }

$dotnet = "$env:ProgramFiles\dotnet\dotnet.exe"
$version = ([xml](Get-Content Ripple\Ripple.csproj)).Project.PropertyGroup.Version | Where-Object { $_ }
if (-not (Select-String -Path CHANGELOG.md -SimpleMatch "## [$version]" -Quiet)) { throw "CHANGELOG.md has no entry for $version" }
foreach ($old in 'build', 'releases') { if (Test-Path $old) { Remove-Item $old -Recurse -Force } }

# Self-contained: the other computer does not need .NET.
Invoke-Checked $dotnet publish Ripple -c Release -r win-x64 --self-contained -p:PublishReadyToRun=true -p:DebugType=none -o build\app
Invoke-Checked $dotnet tool restore
Invoke-Checked $dotnet vpk pack --packId JasmineTong2.Ripple --packVersion $version --packTitle Ripple --packAuthors JasmineTong2 `
    --packDir build\app --mainExe Ripple.exe --runtime win-x64 --icon Ripple\Assets\Ripple.ico --shortcuts StartMenuRoot --outputDir build\packed

# Only the installer is kept. The other files Velopack makes are for automatic updates, which are not in use yet.
New-Item releases -ItemType Directory | Out-Null
Move-Item build\packed\JasmineTong2.Ripple-win-Setup.exe "releases\Ripple-Setup-$version.exe"
Remove-Item build -Recurse -Force
Get-Item "releases\Ripple-Setup-$version.exe" | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
