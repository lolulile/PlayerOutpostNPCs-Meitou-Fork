param([string]$MeitouDir,[switch]$CheckClient)
$ErrorActionPreference='Stop'
function Resolve-MeitouClient {
    param([Parameter(Mandatory=$true)][ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+$')][string]$Version,
          [string]$MeitouDir, [switch]$ForLaunch)
    if ([string]::IsNullOrWhiteSpace($MeitouDir)) {
        $folder = Join-Path $env:LOCALAPPDATA 'Meitou'
        $settings = Join-Path $folder 'launcher.json'
        if (Test-Path -LiteralPath $settings -PathType Leaf) {
            try {
                $cfg = Get-Content -LiteralPath $settings -Raw -Encoding UTF8 -ErrorAction Stop | ConvertFrom-Json -ErrorAction Stop
                if ($cfg -isnot [pscustomobject]) { throw 'Expected a JSON object' }
                $prop = $cfg.PSObject.Properties['InstallFolder']
                if ($null -ne $prop -and $null -ne $prop.Value) {
                    if ($prop.Value -isnot [string]) { throw 'Invalid InstallFolder' }
                    if (![string]::IsNullOrWhiteSpace($prop.Value)) { $folder = $prop.Value }
                }
            } catch { throw "Cannot read $settings. $_" }
        }
        if (![IO.Path]::IsPathRooted($folder)) { throw "Invalid InstallFolder: $folder" }
        $MeitouDir = Join-Path $folder "versions/$Version"
    }
    $file = if ($ForLaunch) { 'MeitouClient.exe' } else { 'MeitouClient.dll' }
    $path = Join-Path $MeitouDir $file
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Meitou Client $Version not found: $path" }
    $resolved = (Resolve-Path -LiteralPath $MeitouDir -ErrorAction Stop).Path
    Write-Host "Meitou Client $Version | $resolved"
    return $resolved
}
$abs=Resolve-MeitouClient -Version '0.64.0' -MeitouDir $MeitouDir
if ($CheckClient) { return }
Push-Location $PSScriptRoot
try {
    $ErrorActionPreference = 'Stop'
    $refs = (Resolve-Path -LiteralPath $abs).Path
    foreach ($dll in '0Harmony.dll','Meitou.Core.dll','Meitou.Data.dll','Meitou.Simulation.dll','MeitouClient.dll') {
        $path = Join-Path $refs $dll
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing: $path" }
    }
    foreach ($line in Get-Content -LiteralPath './tests/Meitou-0.64.0.sha256') {
        $hex,$file=$line -split ' ',2
        if ((Get-FileHash -LiteralPath (Join-Path $refs $file)).Hash -ne $hex) {throw "Unexpected 0.64.0 reference: $file"}
    }

    foreach ($project in 'src','tests/Smoke') {
        & dotnet build $project -c Release --disable-build-servers "-p:MeitouDir=$refs" -p:UseSharedCompilation=false -warnaserror
        if ($LASTEXITCODE -ne 0) {throw "Build failed: $project"}
    }
    & dotnet tests/Smoke/bin/Release/net11.0/Smoke.dll
    if ($LASTEXITCODE -ne 0) {throw 'ModHost check failed'}
    Write-Host 'PASS PON 0.0.42 on 0.64.0'
} finally { Pop-Location }
