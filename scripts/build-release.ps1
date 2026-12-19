[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64',
    [string]$OutputDir = ''
)

$ErrorActionPreference = 'Stop'

if (-not $OutputDir) {
    $OutputDir = Join-Path $PSScriptRoot '..\artifacts\release'
}
$OutputDir = [System.IO.Path]::GetFullPath($OutputDir)
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    $env:PATH = "$env:USERPROFILE\.dotnet;$env:PATH"
}
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw '找不到 dotnet。请安装 .NET 10 SDK，或把 %USERPROFILE%\.dotnet 加入 PATH。'
}

$project = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\src\CircuitSim.App\CircuitSim.App.csproj'))
$samples = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\samples'))
$readme = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\README.md'))
$docs = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\docs'))
$publishDir = Join-Path $OutputDir "CircuitSim-$Runtime"

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
if (Test-Path $publishDir) {
    Remove-Item -Recurse -Force $publishDir
}

Write-Host "发布项目：$project"
dotnet publish $project -c $Configuration -r $Runtime --self-contained true -o $publishDir --nologo
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish 失败，退出码 $LASTEXITCODE。"
}

$samplesOut = Join-Path $publishDir 'samples'
New-Item -ItemType Directory -Force -Path $samplesOut | Out-Null
Copy-Item (Join-Path $samples '*.circ.json') $samplesOut -Force
if (Test-Path $readme) {
    Copy-Item $readme (Join-Path $publishDir 'README.md') -Force
}
if (Test-Path $docs) {
    Copy-Item $docs (Join-Path $publishDir 'docs') -Recurse -Force
}

$zip = Join-Path $OutputDir "CircuitSim-$Runtime.zip"
if (Test-Path $zip) {
    Remove-Item -Force $zip
}
Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $zip -Force

Write-Host "发布目录：$publishDir"
Write-Host "压缩包：$zip"
