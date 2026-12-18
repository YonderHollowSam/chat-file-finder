# SPDX-License-Identifier: MPL-2.0
#requires -Version 7.2
# Maintenance only. This script never makes a network request or exports a private key.
[CmdletBinding()]
param(
    [string]$ReleasePath,
    [string]$CompatibilityFile=(Join-Path $PSScriptRoot '..\compatibility.json'),
    [string]$Destination=(Join-Path $PSScriptRoot '..\artifacts\feed'),
    [ValidateRange(1,90)][int]$Days=30,
    [ValidateRange(0,9223372036854775806)][long]$AfterSequence=0,
    [string]$KeyName=''
)
$ErrorActionPreference='Stop'
if (!$IsWindows) {throw 'Windows CNG required'}
if ([string]::IsNullOrWhiteSpace($KeyName) -or ![Security.Cryptography.CngKey]::Exists($KeyName)) {throw 'Signing key unavailable on this machine'}
$dest=[IO.Path]::GetFullPath($Destination)
if ($dest.StartsWith('\\') -or [IO.DriveInfo]::new($dest.Substring(0,1)).DriveType -eq 'Network') {throw 'Select a local destination'}
$record=Get-Content -LiteralPath $CompatibilityFile -Raw | ConvertFrom-Json -AsHashtable
foreach ($name in $record.Keys) {
    if ($name -notmatch '^\d+\.\d+\.\d+\.\d+$' -or $record[$name] -notmatch '^[\dA-Fa-f]{64}$') {throw 'Invalid compatibility table'}
}
$key=[Security.Cryptography.CngKey]::Open($KeyName)
$signer=[Security.Cryptography.ECDsaCng]::new($key)
try {
    $pin=[Convert]::ToBase64String($signer.ExportSubjectPublicKeyInfo())
    if (!(Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot '..\src\Core\UpdateCatalog.cs')).Contains('"'+$pin+'"')) {
        throw 'Signing key is not pinned by this source tree'
    }
    $null=New-Item -Force -ItemType Directory -Path $dest
    $release=$null
    if ($ReleasePath) {
        $f=Get-Item -LiteralPath $ReleasePath
        if($f.Name -ne 'ChatFileFinder.exe' -or $f.Length -gt 160MB) {throw 'Unexpected asset'}
        $version=$f.VersionInfo.ProductVersion.Split('+')[0]
        if($version -notmatch '^\d+\.\d+\.\d+(-preview\.\d+)?$'){throw 'Unexpected version'}
        $hash=(Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        $asset=Join-Path $dest ($hash+'.exe')
        if(!(Test-Path -LiteralPath $asset)) { [IO.File]::Copy($f.FullName,$asset,$false) }
        if((Get-FileHash -LiteralPath $asset).Hash -ne $hash){throw 'Staged file changed'}
        $release=[ordered]@{Version=$version;Size=$f.Length;Sha256=$hash}
    }
    $now=[DateTimeOffset]::UtcNow
    $payload=[ordered]@{
        Product='chat-file-finder/win-x64/1'
        Sequence=[Math]::Max($now.ToUnixTimeMilliseconds(),[long]($AfterSequence+1))
        Issued=$now.ToString('o')
        Expires=$now.AddDays($Days).ToString('o')
        Compatibility=$record
        Release=$release
    }
    $bytes=[Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject $payload -Depth 6 -Compress))
    $signature=$signer.SignData($bytes,[Security.Cryptography.HashAlgorithmName]::SHA256,
        [Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)
    $envData=[ordered]@{ Payload=[Convert]::ToBase64String($bytes);Signature=[Convert]::ToBase64String($signature) }
    $target=Join-Path $dest 'catalog.json'
    $draft=$target+'.'+[guid]::NewGuid().ToString('N')
    $envData | ConvertTo-Json -Compress | Set-Content -LiteralPath $draft -Encoding utf8NoBOM
    [IO.File]::Move($draft,$target,$true)
    Write-Output "Signed local catalog $target (sequence $($payload.Sequence))"
} finally {
    $signer.Dispose()
    $key.Dispose()
}
