param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [string]$TargetDll = '',
    [string]$RevitVersion = '2024',
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$loaderProject = Join-Path $PSScriptRoot 'KTool.Loader.csproj'

if ([string]::IsNullOrWhiteSpace($TargetDll)) {
    $TargetDll = Join-Path $repoRoot ("bin\$Configuration\Dim.dll")
}
$TargetDll = [IO.Path]::GetFullPath($TargetDll)

if (-not $SkipBuild) {
    dotnet build (Join-Path $repoRoot 'Dim.csproj') -c $Configuration -p:SkipRevitDeploy=true
    if ($LASTEXITCODE -ne 0) { throw 'Dim build failed.' }
    dotnet build $loaderProject -c $Configuration
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
}

if (!(Test-Path -LiteralPath $TargetDll -PathType Leaf)) { throw "Missing target: $TargetDll" }
$builtLoaderDll = Join-Path $repoRoot ("bin\$Configuration\Loader\KTool.Loader.dll")
if (-not (Test-Path -LiteralPath $builtLoaderDll -PathType Leaf)) {
    throw "Built KTool.Loader.dll was not found: $builtLoaderDll"
}

$installDir = Join-Path $env:APPDATA 'KTool\Loader'
New-Item -ItemType Directory -Path $installDir -Force | Out-Null
$installedLoaderDll = Join-Path $installDir 'KTool.Loader.dll'

$needCopy = $true
if (Test-Path -LiteralPath $installedLoaderDll -PathType Leaf) {
    $srcHash = (Get-FileHash -LiteralPath $builtLoaderDll -Algorithm SHA256).Hash
    $dstHash = (Get-FileHash -LiteralPath $installedLoaderDll -Algorithm SHA256).Hash
    if ($srcHash -eq $dstHash) {
        $needCopy = $false
    }
}

if ($needCopy) {
    try {
        Copy-Item -LiteralPath $builtLoaderDll -Destination $installedLoaderDll -Force
    }
    catch {
        throw "Could not update $installedLoaderDll (close Revit once to install or upgrade KTool.Loader.dll). Original error: $($_.Exception.Message)"
    }
}

$configPath = Join-Path $installDir 'KTool.Loader.config.json'
$configJson = @{
    targetDll = $TargetDll
} | ConvertTo-Json
Set-Content -LiteralPath $configPath -Value $configJson -Encoding UTF8

$addinDir = Join-Path $env:APPDATA ("Autodesk\Revit\Addins\$RevitVersion")
New-Item -ItemType Directory -Path $addinDir -Force | Out-Null
$addinPath = Join-Path $addinDir 'Dim.addin'

if (Test-Path -LiteralPath $addinPath -PathType Leaf) {
    $existingContent = Get-Content -LiteralPath $addinPath -Raw
    if ($existingContent -notmatch 'SDK_HD\.KTool\.Loader\.LoaderApp') {
        $backupPath = $addinPath + '.bak-' + (Get-Date -Format 'yyyyMMdd-HHmmss')
        Copy-Item -LiteralPath $addinPath -Destination $backupPath -Force
        Write-Host "Backed up previous Dim.addin to: $backupPath"
    }
}

$addinXml = @"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>KTool (Hot-Reload Loader)</Name>
    <Assembly>$installedLoaderDll</Assembly>
    <AddInId>3f8a2c64-9b1e-4d57-a6c3-7e0d5b12f948</AddInId>
    <FullClassName>SDK_HD.KTool.Loader.LoaderApp</FullClassName>
    <VendorId>SDKHD</VendorId>
    <VendorDescription>KTool Hot-Reload Loader for Revit $RevitVersion</VendorDescription>
  </AddIn>
</RevitAddIns>
"@

Set-Content -LiteralPath $addinPath -Value $addinXml -Encoding UTF8

Write-Host "Installed KTool Hot-Reload Loader:"
Write-Host "  Loader DLL : $installedLoaderDll"
Write-Host "  Target DLL : $TargetDll"
Write-Host "  Manifest   : $addinPath"
Write-Host "Restart Revit once to activate the loader. After that, you can rebuild Dim.dll without closing Revit."
