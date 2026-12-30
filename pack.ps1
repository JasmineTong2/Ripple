# Builds the installer: .\pack.ps1  ->  releases\Ripple-Setup-<version>.exe
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
function Invoke-Checked { & $args[0] $args[1..($args.Count - 1)]; if ($LASTEXITCODE) { throw "$($args[0]) failed" } }

$dotnet = "$env:ProgramFiles\dotnet\dotnet.exe"
$version = ([xml](Get-Content Ripple\Ripple.csproj)).Project.PropertyGroup.Version | Where-Object { $_ }
if (Test-Path build) { Remove-Item build -Recurse -Force }

# Self-contained: the other computer does not need .NET.
Invoke-Checked $dotnet publish Ripple -c Release -r win-x64 --self-contained -p:PublishReadyToRun=true -p:DebugType=none -o build
Invoke-Checked $dotnet tool restore
Invoke-Checked $dotnet vpk pack --packId JasmineTong2.Ripple --packVersion $version --packTitle Ripple --packAuthors JasmineTong2 `
    --packDir build --mainExe Ripple.exe --runtime win-x64 --icon Ripple\Assets\Ripple.ico --shortcuts StartMenuRoot --outputDir releases
Copy-Item releases\JasmineTong2.Ripple-win-Setup.exe "releases\Ripple-Setup-$version.exe" -Force
Get-Item "releases\Ripple-Setup-$version.exe" | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
