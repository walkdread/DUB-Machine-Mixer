#Requires -Version 5.1
<#
.SYNOPSIS
    DubStemMix for Windows: build, test, run, publish and clean.

.DESCRIPTION
    The same targets as the Makefile, for machines without GNU make.
    Run from anywhere: the script switches to its own folder.

.EXAMPLE
    .\make.ps1 build
    .\make.ps1 test
    .\make.ps1 run
    .\make.ps1 run-exe
    .\make.ps1 run-exe -Project 'C:\Music\song.dubstem'
    .\make.ps1 package -Version 0.2.1
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [string] $Target = 'help',

    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Debug',

    [string] $Runtime = 'win-x64',

    [string] $Version = '0.2.1',

    [string] $Project = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$InvocationDir = (Get-Location).ProviderPath
Set-Location -LiteralPath $PSScriptRoot

$Solution = 'DubStemMix.sln'
$App = 'src/DubStemMix.App/DubStemMix.App.csproj'
$Tests = 'tests/DubStemMix.Core.Tests/DubStemMix.Core.Tests.csproj'
$PublishDir = "artifacts/publish/$Runtime"
$Zip = "artifacts/DubStemMix-$Version-$Runtime.zip"

$script:Dotnet = if ($env:DOTNET) {
    $env:DOTNET
}
elseif (Test-Path -LiteralPath '.dotnet/dotnet.exe') {
    (Resolve-Path -LiteralPath '.dotnet/dotnet.exe').Path
}
elseif (Test-Path -LiteralPath '../.dotnet/dotnet.exe') {
    (Resolve-Path -LiteralPath '../.dotnet/dotnet.exe').Path
}
else {
    'dotnet'
}

function Invoke-Dotnet {
    param([Parameter(Mandatory = $true)][string[]] $Arguments)

    Write-Host "> $script:Dotnet $($Arguments -join ' ')" -ForegroundColor DarkGray
    & $script:Dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet failed with exit code $LASTEXITCODE"
    }
}

function Invoke-Restore {
    Invoke-Dotnet -Arguments @('restore', $Solution)
}

function Invoke-Build {
    Invoke-Restore
    Invoke-Dotnet -Arguments @('build', $Solution, '-c', $Configuration, '--no-restore')
}

function Invoke-Tests {
    Invoke-Dotnet -Arguments @('test', $Tests, '-c', $Configuration, '--logger', 'console;verbosity=normal')
}

function Invoke-Publish {
    New-Item -ItemType Directory -Force -Path $PublishDir | Out-Null
    Invoke-Dotnet -Arguments @(
        'publish', $App, '-c', 'Release', '-r', $Runtime, '--self-contained', 'true',
        '-o', $PublishDir,
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:DebugType=None',
        '-p:DebugSymbols=false',
        "-p:Version=$Version"
    )
}

function Invoke-RunExe {
    $exe = Join-Path $PublishDir 'DubStemMix.exe'
    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
        throw "No published exe at '$exe'. Run '.\make.cmd publish' first."
    }

    $projectPath = $Project
    if (-not [string]::IsNullOrWhiteSpace($projectPath)) {
        if (-not [System.IO.Path]::IsPathRooted($projectPath)) {
            $projectPath = Join-Path $InvocationDir $projectPath
        }

        $projectPath = [System.IO.Path]::GetFullPath($projectPath)
        if (-not (Test-Path -LiteralPath $projectPath -PathType Leaf)) {
            throw "Project file not found: '$projectPath'."
        }
    }

    $exePath = (Resolve-Path -LiteralPath $exe).Path
    $workingDirectory = (Resolve-Path -LiteralPath $PublishDir).Path
    Write-Host "> $exePath $projectPath" -ForegroundColor DarkGray
    $startArgs = @{
        FilePath = $exePath
        WorkingDirectory = $workingDirectory
    }
    if (-not [string]::IsNullOrWhiteSpace($projectPath)) {
        $startArgs.ArgumentList = @('"' + $projectPath + '"')
    }

    $process = Start-Process @startArgs -PassThru
    Write-Host "Started DubStemMix (PID $($process.Id))." -ForegroundColor Green
}

function Invoke-Package {
    Invoke-Publish
    New-Item -ItemType Directory -Force -Path 'artifacts' | Out-Null
    if (Test-Path -LiteralPath $Zip) {
        Remove-Item -LiteralPath $Zip -Force
    }

    Get-ChildItem -LiteralPath $PublishDir -File |
        Where-Object { $_.Extension -in '.pdb', '.lib' } |
        Remove-Item -Force
    $items = Get-ChildItem -LiteralPath $PublishDir | Select-Object -ExpandProperty FullName
    Compress-Archive -Path $items -DestinationPath $Zip -Force
    Write-Host "Package: $Zip" -ForegroundColor Green
}

function Invoke-Clean {
    Get-ChildItem -Path 'src', 'tests' -Recurse -Directory -Include 'bin', 'obj' -ErrorAction SilentlyContinue |
        Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -Path 'artifacts' -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host 'Clean.'
}

function Show-Help {
    Write-Host 'DubStemMix for Windows' -ForegroundColor Yellow
    Write-Host ''
    Write-Host '  .\make.cmd restore       Restore NuGet packages'
    Write-Host '  .\make.cmd build         Build the solution (Debug)'
    Write-Host '  .\make.cmd test          Run the unit tests'
    Write-Host '  .\make.cmd run           Run the app from source'
    Write-Host '  .\make.cmd run-exe       Run the published exe'
    Write-Host '  .\make.cmd format        Format the C# sources'
    Write-Host '  .\make.cmd format-check  Fail if sources are not formatted'
    Write-Host '  .\make.cmd check         Format check + build + tests'
    Write-Host '  .\make.cmd publish       Self-contained single-file build'
    Write-Host '  .\make.cmd package       Publish and zip'
    Write-Host '  .\make.cmd clean         Remove bin, obj and artifacts'
    Write-Host '  .\make.cmd info          Show the .NET SDK and OS in use'
    Write-Host ''
    Write-Host "  SDK: $script:Dotnet"
    Write-Host '  Options: -Configuration Release, -Runtime win-x64, -Version 0.2.1, -Project <file>'
}

switch ($Target.ToLowerInvariant()) {
    'help' { Show-Help }
    'restore' { Invoke-Restore }
    'build' { Invoke-Build }
    'test' { Invoke-Tests }
    'run' { Invoke-Dotnet -Arguments @('run', '--project', $App, '-c', $Configuration) }
    'run-exe' { Invoke-RunExe }
    'format' { Invoke-Dotnet -Arguments @('format', $Solution) }
    'format-check' { Invoke-Dotnet -Arguments @('format', $Solution, '--verify-no-changes') }
    'check' {
        Invoke-Dotnet -Arguments @('format', $Solution, '--verify-no-changes')
        Invoke-Build
        Invoke-Tests
    }
    'publish' { Invoke-Publish }
    'package' { Invoke-Package }
    'clean' { Invoke-Clean }
    'info' {
        Write-Host "PowerShell: $($PSVersionTable.PSVersion)"
        Invoke-Dotnet -Arguments @('--info')
    }
    default {
        Show-Help
        throw "Unknown target: $Target"
    }
}
