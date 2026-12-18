# SPDX-License-Identifier: MPL-2.0
#requires -Version 7.2
[CmdletBinding()]
param([switch]$TestOnly,[string]$UpdateBase='')
$ErrorActionPreference='Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_NOLOGO='1'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $version=([xml](Get-Content -LiteralPath Directory.Build.props -Raw)).Project.PropertyGroup.Version
    if ($version -notmatch '^\d+\.\d+\.\d+(-[a-z0-9.]+)?$') { throw 'Invalid build version' }
    $output=Join-Path (Get-Location) "artifacts/release/$version/win-x64"
    if ($UpdateBase -and ($UpdateBase.Length -gt 512 -or
        $UpdateBase -cnotmatch '\Ahttps://(?:[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?\.)+[a-zA-Z]{2,63}/(?:[A-Za-z0-9_-][A-Za-z0-9_.-]*/)*\z' -or
        ([uri]$UpdateBase).Host -match '\.(localhost|local)$')) {throw 'A fixed HTTPS directory with a DNS hostname is required'}
    $sourceZip=& ./scripts/check-source.ps1 -Snapshot
    dotnet run --project tests/Portable/PortableChecks.csproj -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Portable checks failed' }
    dotnet run --project tests/Tests.csproj -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Isolated tests failed' }
    if ($TestOnly) {return}
    dotnet publish src/Desktop/Assistant.csproj -r win-x64 -c Release --self-contained true -o $output --source https://api.nuget.org/v3/index.json "-p:UpdateBase=$UpdateBase" "-p:HelperSourceZip=$sourceZip" -p:PublishSingleFile=true -p:DebugSymbols=false -p:DebugType=None -p:RuntimeFrameworkVersion=10.0.16 -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
    if ($LASTEXITCODE -ne 0) {throw 'Publish failed'}
    $file=Join-Path $output 'ChatFileFinder.exe'
    $hash=(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  ChatFileFinder.exe" | Set-Content -LiteralPath (Join-Path $output 'SHA256SUMS.txt') -Encoding ascii
    $verifyDir=Join-Path $pwd ("artifacts/verify-build/"+[guid]::NewGuid().ToString('N'))
    $null=New-Item -ItemType Directory -Path $verifyDir -Force
    $proc=Start-Process -FilePath $file -ArgumentList '--export-source' -WorkingDirectory $verifyDir -WindowStyle Hidden -Wait -PassThru
    $archive="chat-file-finder-$version-source.zip"
    if($proc.ExitCode -ne 0 -or (Get-FileHash -LiteralPath "$verifyDir/$archive").Hash -ne (Get-FileHash -LiteralPath $sourceZip).Hash){
        throw 'Embedded source archive does not match the checked source'
    }
    Copy-Item -LiteralPath "$verifyDir/$archive" -Destination "artifacts/release/$archive" -Force
    Write-Output "Verified build output $file"
} finally {Pop-Location}
