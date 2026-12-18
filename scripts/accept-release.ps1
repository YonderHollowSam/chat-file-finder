# SPDX-License-Identifier: MPL-2.0
#requires -Version 7.2
# Run against trusted local build output. No publishing, account discovery or app launch.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    & ./scripts/check-source.ps1
    & ./scripts/package-local.ps1 -VerifyOnly
    $version=([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version
    $base="chat-file-finder-$version"
    $release=Join-Path $pwd 'artifacts/release'
    $binary="$release/$version/win-x64/ChatFileFinder.exe"
    $digest=(Get-FileHash -LiteralPath $binary).Hash.ToLowerInvariant()
    $public=[regex]::Match((Get-Content src/Core/UpdateCatalog.cs -Raw),'const string PublicKey="([^"]+)"').Groups[1].Value
    if((Get-Item -LiteralPath $binary).VersionInfo.ProductVersion.Split('+')[0] -cne $version){throw 'Incorrect EXE version'}
    function Read-ArchiveText($Entry) {
        if(!$Entry -or $Entry.Length -gt 131072){throw 'Missing or oversized metadata'}
        $reader=[IO.StreamReader]::new($Entry.Open())
        try{return $reader.ReadToEnd()}finally{$reader.Dispose()}
    }
    function Get-EntryDigest($Entry) {
        if(!$Entry){throw 'Missing file'}
        $stream=$Entry.Open()
        try{return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream))}
        finally{$stream.Dispose()}
    }
    function Assert-ExactLayout($Zip,[string[]]$Required) {
        $names=@($Zip.Entries | Where-Object Name | ForEach-Object FullName)
        if(($names|Sort-Object -Unique).Count -ne $names.Count -or (Compare-Object $Required $names -CaseSensitive)){
            throw 'Archive has duplicate, missing or unexpected files'
        }
        foreach($entry in $Zip.Entries) {
            if($entry.FullName -match '(^[\\/]|\\|:|(^|/)\.\.?(/|$)|//)' -or
                (($entry.ExternalAttributes -shr 16) -band 0xf000) -eq 0xa000){throw 'Unsafe archive entry'}
        }
    }
    $inventory=Get-Content scripts/source-files.txt
    $source=[IO.Compression.ZipFile]::OpenRead("$release/$base-source.zip")
    try {
        Assert-ExactLayout $source $inventory
        foreach($path in $inventory){
            if((Get-EntryDigest $source.GetEntry($path)) -ne (Get-FileHash -LiteralPath $path).Hash){throw "Changed source file $path"}
        }
        "PASS exact source snapshot, $($inventory.Count) entries"
    }finally{$source.Dispose()}
    $runtime=@(
        'Microsoft.NETCore.App.Host.win-x64-LICENSE.TXT'
        'Microsoft.NETCore.App.Host.win-x64-THIRD-PARTY-NOTICES.TXT'
        'Microsoft.NETCore.App.Runtime.win-x64-LICENSE.TXT'
        'Microsoft.NETCore.App.Runtime.win-x64-THIRD-PARTY-NOTICES.TXT'
        'Microsoft.WindowsDesktop.App.Runtime.win-x64-LICENSE'
    )
    foreach($type in 'win-x64','update'){
        $zip=[IO.Compression.ZipFile]::OpenRead("$release/$base-$type.zip")
        try {
            $prefix=if($type -eq 'update'){'updates/'}else{''}
            $files=@('START.md','PREVIEW.md','LICENSE','LICENSING.md',"$base-source.zip",'notices/inventory.json','notices/windows-components.json')+
                @($runtime|ForEach-Object {"notices/$_"})
            $files=@($files|ForEach-Object {"$prefix$_"})+@('updates/catalog.json')
            if($prefix){$files+="updates/$digest.exe"}else{$files+=@('ChatFileFinder.exe','SHA256SUMS.txt')}
            Assert-ExactLayout $zip $files
            if((Get-EntryDigest $zip.GetEntry($prefix+'START.md')) -ne (Get-FileHash docs/START.md).Hash){throw 'Quick start mismatch'}
            if((Get-EntryDigest $zip.GetEntry($prefix+'PREVIEW.md')) -ne (Get-FileHash docs/PREVIEW.md).Hash){throw 'Preview limitations mismatch'}
            if(!$prefix -and (Read-ArchiveText $zip.GetEntry('SHA256SUMS.txt')).Trim() -cne "$digest  ChatFileFinder.exe"){throw 'Portable checksum mismatch'}
            $components=Read-ArchiveText $zip.GetEntry($prefix+'notices/windows-components.json') | ConvertFrom-Json
            if($components.Count -ne 6 -or @($components | Where-Object terms -eq '.NET Library License').Count -ne 5 -or
               @($components | Where-Object { $_.component -eq 'D3DCompiler_47_cor3.dll' -and $_.terms -eq 'Windows SDK License' }).Count -ne 1){
                throw 'Verify native runtime notices'
            }
            $notices=Read-ArchiveText $zip.GetEntry($prefix+'notices/inventory.json') | ConvertFrom-Json
            if(Compare-Object $runtime $notices.file -CaseSensitive){throw 'Missing licensing records'}
            foreach($row in $notices){
                if((Get-EntryDigest $zip.GetEntry($prefix+'notices/'+$row.file)) -ne $row.sha256){throw 'Third-party notice mismatch'}
            }
            $envelope=Read-ArchiveText $zip.GetEntry('updates/catalog.json') | ConvertFrom-Json
            $payload=[Convert]::FromBase64String($envelope.Payload)
            $verifier=[Security.Cryptography.ECDsa]::Create()
            try{
                $used=0
                $verifier.ImportSubjectPublicKeyInfo([Convert]::FromBase64String($public),[ref]$used)
                if(!$verifier.VerifyData($payload,[Convert]::FromBase64String($envelope.Signature),[Security.Cryptography.HashAlgorithmName]::SHA256)){
                    throw 'Untrusted catalog'
                }
            }finally{$verifier.Dispose()}
            $catalog=[Text.Encoding]::UTF8.GetString($payload)|ConvertFrom-Json -AsHashtable
            $now=[DateTimeOffset]::UtcNow
            if($catalog.Product -cne 'chat-file-finder/win-x64/1' -or $catalog.Sequence -le 0 -or
                [DateTimeOffset]$catalog.Issued -gt $now.AddMinutes(5) -or [DateTimeOffset]$catalog.Expires -le $now){
                throw 'Catalog is not current'
            }
            $known=Get-Content compatibility.json -Raw | ConvertFrom-Json -AsHashtable
            if($known.Count -ne $catalog.Compatibility.Count){throw 'Unexpected compatibility entries'}
            foreach($key in $known.Keys){
                if($known[$key] -ne $catalog.Compatibility[$key]){throw 'Compatibility mismatch'}
            }
            if($prefix){
                if($catalog.Release.Version -cne $version -or $catalog.Release.Sha256 -ne $digest -or
                    $catalog.Release.Size -ne (Get-Item -LiteralPath $binary).Length){throw 'Incorrect update payload'}
            }else{
                if($null -ne $catalog.Release){throw 'Unexpected self-update in portable ZIP'}
                $portableSequence=$catalog.Sequence
            }
            "PASS $type archive, exact files, notices, catalog signature and contents"
        }finally{$zip.Dispose()}
    }
    if($catalog.Sequence -le $portableSequence){throw 'Release catalog must be newer than the portable catalog'}
    "PASS local package acceptance $version"
}finally{Pop-Location}
