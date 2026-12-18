# SPDX-License-Identifier: MPL-2.0
#requires -Version 7.2
# Offline packaging. The verify-only branch uses the source tree's pinned public key.
[CmdletBinding()]
param([switch]$VerifyOnly,[string]$KeyName='')
$ErrorActionPreference='Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $version=([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version
    if($version -notmatch '^\d+\.\d+\.\d+(-preview\.\d+)?$'){throw 'Unexpected version'}
    $release=Join-Path $pwd 'artifacts/release'
    $root=Join-Path $release "$version/win-x64"
    $exe=Join-Path $root 'ChatFileFinder.exe'
    $base="chat-file-finder-$version"
    $portable="$base-win-x64.zip"
    $update="$base-update.zip"
    $sourceName="$base-source.zip"
    $list=Join-Path $release "$base-SHA256SUMS.txt"
    $pin=[regex]::Match((Get-Content src/Core/UpdateCatalog.cs -Raw),'const string PublicKey="([^"]+)"').Groups[1].Value
    if(!$pin){throw 'Missing pinned key'}
    function Get-ArchiveDigestList {
        foreach($name in $portable,$update,$sourceName){
            $hash=(Get-FileHash -LiteralPath (Join-Path $release $name)).Hash.ToLowerInvariant()
            "$hash  $name"
        }
    }
    if(!$VerifyOnly){
        if([string]::IsNullOrWhiteSpace($KeyName)){throw 'Specify the local signing key name with -KeyName'}
        $item=Get-Item -LiteralPath $exe
        $digest=(Get-FileHash -LiteralPath $exe).Hash.ToLowerInvariant()
        if($item.VersionInfo.ProductVersion.Split('+')[0] -ne $version -or
           (Get-Content -LiteralPath "$root/SHA256SUMS.txt" -Raw).Trim() -cne "$digest  ChatFileFinder.exe"){
            throw 'Build the matching EXE and checksum first'
        }
        $snapshot=& ./scripts/check-source.ps1 -Snapshot
        if((Get-FileHash -LiteralPath $snapshot).Hash -ne (Get-FileHash -LiteralPath "$release/$sourceName").Hash){
            throw 'Source changed after build. Rebuild before packaging.'
        }
        $stage=Join-Path $pwd ("artifacts/pack/"+[guid]::NewGuid().ToString('N'))
        $app=Join-Path $stage 'app'
        $feed=Join-Path $stage 'updates'
        $licenses=Join-Path $app 'notices'
        $null=New-Item -ItemType Directory -Path $licenses -Force
        Copy-Item -LiteralPath $exe,"$root/SHA256SUMS.txt",'docs/START.md','docs/LICENSING.md','docs/PREVIEW.md','LICENSE',"$release/$sourceName"  -Destination $app
        $assets=Get-Content src/Desktop/obj/project.assets.json -Raw | ConvertFrom-Json -AsHashtable
        $deps=Get-Content 'src/Desktop/obj/Release/net10.0-windows/win-x64/ChatFileFinder.deps.json' -Raw | ConvertFrom-Json -AsHashtable
        if(!$deps.libraries.Contains("ChatFileFinder/$version")){throw 'Mismatched build metadata'}
        $coreVersion=$null
        foreach($id in $deps.libraries.Keys){
            if($id -match '^runtimepack\.Microsoft\.NETCore\.App\.Runtime\.win-x64/(\d+\.\d+\.\d+)$'){$coreVersion=$Matches[1]}
            elseif($id -notmatch '^(runtimepack\.Microsoft\.WindowsDesktop\.App\.Runtime\.win-x64|Microsoft\.NET\.ILLink\.Tasks|ChatFileFinder|Core|ChatFileFinder\.Portable)/'){throw "Review new dependency $id"}
        }
        if(!$coreVersion -or !$deps.libraries.Contains("runtimepack.Microsoft.WindowsDesktop.App.Runtime.win-x64/$coreVersion")){
            throw 'Inconsistent Windows runtime packs'
        }
        $nativePolicy=@{
            'coreclr.dll'='.NET Library License'
            'Microsoft.DiaSymReader.Native.amd64.dll'='.NET Library License'
            'PresentationNative_cor3.dll'='.NET Library License'
            'vcruntime140_cor3.dll'='.NET Library License'
            'wpfgfx_cor3.dll'='.NET Library License'
            'D3DCompiler_47_cor3.dll'='Windows SDK License'
        }
        $native=@()
        $inventory=foreach($id in 'Microsoft.NETCore.App.Host.win-x64','Microsoft.NETCore.App.Runtime.win-x64','Microsoft.WindowsDesktop.App.Runtime.win-x64'){
            $relative=$id.ToLowerInvariant()+"/$coreVersion"
            $source=$assets.packageFolders.Keys | ForEach-Object {Join-Path $_ $relative} |
                Where-Object {Test-Path -LiteralPath $_ -PathType Container} | Select-Object -First 1
            if(!$source){throw "Missing pack $id"}
            $desc=[xml](Get-Content -LiteralPath (Join-Path $source ($id+'.nuspec')) -Raw)
            $metadata=$desc.package.metadata
            if($metadata.id -ne $id -or $metadata.version -ne $coreVersion -or $metadata.license.InnerText -ne 'MIT'){throw "Review license for $id"}
            foreach($binary in Get-ChildItem -Path "$source/runtimes/win-x64/native/*" -File){
                if($nativePolicy.ContainsKey($binary.Name)){
                    $native+=[ordered]@{package=$id;version=$coreVersion;component=$binary.Name;terms=$nativePolicy[$binary.Name];sha256=(Get-FileHash -LiteralPath $binary.FullName).Hash}
                }
            }
            $docs=@(Get-ChildItem -LiteralPath $source -File | Where-Object Name -Match '^(LICENSE|THIRD-PARTY-NOTICES)(\.TXT)?$')
            if(!($docs.Name -match '^LICENSE') -or ($id -like 'Microsoft.NETCore*' -and !($docs.Name -match 'NOTICES'))){throw "License missing for $id"}
            foreach($doc in $docs){
                $target=$id+'-'+$doc.Name
                Copy-Item -LiteralPath $doc.FullName -Destination (Join-Path $licenses $target)
                [ordered]@{package=$id;version=$coreVersion;nugetLicense='MIT';file=$target;sha256=(Get-FileHash -LiteralPath $doc.FullName).Hash}
            }
        }
        if(Compare-Object @($nativePolicy.Keys) @($native.component)){throw 'Review Windows component and runtime license inventory'}
        $native | Sort-Object {$_['component']} | ConvertTo-Json | Set-Content -LiteralPath "$licenses/windows-components.json" -Encoding utf8NoBOM
        $inventory | ConvertTo-Json | Set-Content -LiteralPath "$licenses/inventory.json" -Encoding utf8NoBOM
        & ./scripts/new-catalog.ps1 -KeyName $KeyName -Destination "$app/updates"
        $portableEnvelope=Get-Content -LiteralPath "$app/updates/catalog.json" -Raw | ConvertFrom-Json
        $portableCatalog=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($portableEnvelope.Payload)) | ConvertFrom-Json
        & ./scripts/new-catalog.ps1 -KeyName $KeyName -Destination $feed -ReleasePath $exe -AfterSequence $portableCatalog.Sequence
        $null=New-Item -ItemType Directory -Path "$root/updates" -Force
        Copy-Item -LiteralPath "$app/updates/catalog.json" -Destination "$root/updates/catalog.json"
        Copy-Item -LiteralPath "$app/LICENSE","$app/START.md","$app/PREVIEW.md","$app/LICENSING.md","$app/$sourceName",$licenses -Destination $feed -Recurse
        Compress-Archive -Path "$app/*" -DestinationPath "$release/$portable" -Force -CompressionLevel Fastest
        Compress-Archive -LiteralPath $feed -DestinationPath "$release/$update" -Force -CompressionLevel Fastest
        Get-ArchiveDigestList | Set-Content -LiteralPath $list -Encoding ascii
        $key=[Security.Cryptography.CngKey]::Open($KeyName)
        $signer=[Security.Cryptography.ECDsaCng]::new($key)
        try{
            if([Convert]::ToBase64String($signer.ExportSubjectPublicKeyInfo()) -cne $pin){throw 'Unrecognized signer'}
            $signature=$signer.SignData([IO.File]::ReadAllBytes($list),[Security.Cryptography.HashAlgorithmName]::SHA256)
            [IO.File]::WriteAllBytes("$list.sig",$signature)
        }finally{$signer.Dispose();$key.Dispose()}
        Write-Output "Staged preview in $stage"
    }
    $verifier=[Security.Cryptography.ECDsa]::Create()
    try{
        $used=0
        $verifier.ImportSubjectPublicKeyInfo([Convert]::FromBase64String($pin),[ref]$used)
        if(!$verifier.VerifyData([IO.File]::ReadAllBytes($list),[IO.File]::ReadAllBytes("$list.sig"),[Security.Cryptography.HashAlgorithmName]::SHA256)){
            throw 'Checksum signature rejected'
        }
        if(((Get-ArchiveDigestList) -join "|") -cne ((Get-Content -LiteralPath $list) -join "|")){throw 'Archive digest mismatch'}
    }finally{$verifier.Dispose()}
    foreach($name in $portable,$update){
        $zip=[IO.Compression.ZipFile]::OpenRead("$release/$name")
        try{
            $bin=@($zip.Entries | Where-Object Name -Like '*.exe')
            if($bin.Count -ne 1 -or !$zip.GetEntry("updates/catalog.json")){throw "Invalid layout in $name"}
            $stream=$bin[0].Open()
            try{$actual=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream))}
            finally{$stream.Dispose()}
            if($actual -ne (Get-FileHash -LiteralPath $exe).Hash){throw "Wrong executable in $name"}
            $prefix=if($name -eq $portable){''}else{'updates/'}
            if(!$zip.GetEntry($prefix+'notices/inventory.json')){throw 'Missing notices'}
            foreach($doc in @{'LICENSE'='LICENSE';'LICENSING.md'='docs/LICENSING.md';$sourceName="$release/$sourceName"}.GetEnumerator()){
                $entry=$zip.GetEntry($prefix+$doc.Key)
                if(!$entry){throw "Missing $($doc.Key)"}
                $stream=$entry.Open()
                try{$hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream))}finally{$stream.Dispose()}
                if($hash -ne (Get-FileHash -LiteralPath $doc.Value).Hash){throw "Mismatch in $($doc.Key)"}
            }
            Write-Output "Verified $name"
        }finally{$zip.Dispose()}
    }
} finally {Pop-Location}
