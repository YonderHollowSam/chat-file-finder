# SPDX-License-Identifier: MPL-2.0
#requires -Version 7.2
[CmdletBinding()]
param([switch]$Snapshot)
$ErrorActionPreference='Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $root=(Get-Location).ProviderPath
    $files=@(Get-Content -LiteralPath 'scripts/source-files.txt' | Where-Object {$_ -ne ''})
    if($files.Count -lt 1 -or ($files | Sort-Object -Unique).Count -ne $files.Count){throw 'Invalid source file inventory'}
    foreach($required in 'LICENSE','scripts/source-files.txt','docs/LICENSING.md','src/Desktop/Assistant.csproj','Directory.Build.props'){
        if($files -cnotcontains $required){throw "Missing required source $required"}
    }
    if(Test-Path -LiteralPath '.git'){
        $tracked=@(git -c core.quotepath=false ls-files --cached --others --exclude-standard | Sort-Object -Unique)
        if($LASTEXITCODE -ne 0){throw 'Cannot inspect repository'}
        if(Compare-Object $files $tracked -CaseSensitive){throw 'Review changed file inventory in scripts/source-files.txt'}
    }
    # Include every compile input even in a clean extraction without a Git repository.
    foreach($inputFile in Get-ChildItem -LiteralPath 'src','tests' -Recurse -File -Force){
        $rel=[IO.Path]::GetRelativePath($root,$inputFile.FullName).Replace('\','/')
        if($rel -notmatch '/(obj|bin)/' -and $files -cnotcontains $rel){throw "Undeclared build input $rel"}
    }
    if((Get-FileHash -LiteralPath LICENSE).Hash -ne 'FAB3DD6BDAB226F1C08630B1DD917E11FCB4EC5E1E020E2C16F83A0A13863E85'){
        throw 'Restore the unmodified Mozilla MPL 2.0 plain text (LF)'
    }
    $contents=@{}
    $images=@{
        'docs/images/poster-en.png'='26A413ED390DB69C5DB0562454814C33C2FBCE493416D1E5A9F1ED4161656001'
        'docs/images/poster.png'='6FFE629D98024E1C0979EFE753310392A1DB611336960B79ABFE9269A0EF6E78'
        'docs/images/social-en.png'='B35D65211BCE29D756F371766C74E496F5647379E77B3C78A55D87F79D3E2805'
        'docs/images/social.png'='55F6E99306095ED296465E7A613EF507F3A86646FA07BC6413398DC1814C6F31'
        'docs/images/tour-en.gif'='E582C5E44C121D97C9C455E52EBE6782FB9417CD659DFEB557BE11BC67E41BE6'
        'docs/images/tour.gif'='5BA43577EF58679FEF6122E9AEE7CAD35F5B34EC082D24106BAE73CCD49526BB'
        'docs/images/usage-en.png'='72005FA2E7D91331146D0215FEB60F23AE89F92E4FED239BF77BA442B7D86EBA'
        'docs/images/usage.png'='6373CD7EC09CC514F80BA4C17FD699F9EC098933949D9DE5A5E91183C7C163D1'
        'src/Desktop/Graphite.ico'='26DAA949389EC6B16E74948150FE8E93F1C7A96B09866247BBE7219E75CE586D'
        'src/Desktop/Graphite.png'='068C2949887295B4147F51815B34A025AC421764401CDAB688F502510167844C'
        'docs/images/launcher.png'='B659221556C8C3C3477C9A16DFF6AF19E12E78C594065CDC67890C6F34ED0409'
        'docs/images/launcher-en.png'='D8B5E6CE8FD38E1CBC86017885B7CC18C78B01E4CC23C48F5F4D2F930990A191'
        'docs/images/files.png'='46BC7B654795A2A445946F7764FF3188F6040A498E7148FEB347C937773636EF'
        'docs/images/files-en.png'='5E382FB5BA13AB72B1FEC1005B938464605737ABCC84528472CF213C2A5DA248'
        'docs/images/evidence.png'='E4DFB1A51704EDAFA63681ADFB949BC4D289B547EFE941930373131BF1F282C0'
        'docs/images/evidence-en.png'='5CEB39D13DB191F54C6D1BCDFA6DABCB704E1A2FED0EEA0470D2C05904CD6595'
    }
    $text='^(?:LICENSE|scripts/source-files\.txt|[a-zA-Z0-9_-]+(?:\.en)?\.md|\.gitignore|\.gitattributes|Directory\.Build\.props|ChatFileFinder\.sln|compatibility\.json|(?:src|scripts|docs|tests|\.github)/[a-zA-Z0-9_./-]+\.(?:cs|csproj|xaml|ps1|py|md|yml|yaml))$'
    $sensitive=@(
        '(?i)\b[A-Z]:[\\/]([^\\/:\r\n]+[\\/]){1,8}\.codex[\\/](?:sessions|auth\.json)',
        '(?i)(?:^|[\s=])(?:ssh://|git@)[^/\s]+[:/][^\s]+\.git',
        '(?i)(?:\b[0-9A-F]{8}-[0-9A-F]{4}-7[0-9A-F]{3}-[89ab][0-9A-F]{3}-[0-9A-F]{12}\b)',
        '(?i)\b[a-z0-9._%+-]+@(?!example\.(?:org|com|net)\b|[a-z0-9.-]+\.invalid\b)[a-z0-9.-]+\.[a-z]{2,}\b',
        '(?i)(?:^|[\s"''=])/(?:Users|home)/[^/\s]+/',
        '(?i)\b(?:xox[baprs]-|sess-|ghs_|glpat-|npm_)[a-zA-Z0-9._-]{16,}',
        '\beyJ[A-Za-z0-9_-]{6,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}',
        '(?i)\b(?:authorization|set-cookie|cookie|x-api-key)["'']?\s*[:=]\s*["'']?[a-zA-Z0-9._%+/=-]{16,}',
        '\bAKIA[A-Z0-9]{16}\b',
        '(?i)\b[A-Z]:[\\/](?:Users|Documents and Settings)[\\/][^\\/\s]+',
        '(?i)\b[A-Z]:[\\/]AI\s+codex[\\/]',
        '(?i)\b(?:sk-(?:proj-)?|github_pat_|gh[pousr]_)[a-zA-Z0-9_-]{18,}',
        '(?i)\bBearer\s+[a-zA-Z0-9_./+=-]{18,}',
        '-----BEGIN (?:ENCRYPTED |RSA |EC |OPENSSH )?PRIVATE KEY-----',
        '(?i)\b(?:access_token|refresh_token|api_key|password)\s*[:=]\s*["''][^"''\s]{8,}',
        '(?i)\b(?:resp|req)_[a-z0-9]{24,}'
    )
    $problems=@()
    foreach($f in $files){
        if($f -cnotmatch '^[A-Za-z0-9_./-]+$' -or $f -match '(^/|//|(^|/)\.{1,2}(/|$))'){throw 'Unsafe inventory entry'}
        $full=[IO.Path]::GetFullPath((Join-Path $root $f))
        if (!$full.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase) -or
            $f -match '(^|/)(bin|obj|out|artifacts|\.git|\.codex|\.build|archive|checks|\.{1,2})(/|$)') {
            $problems+="Unexpected path $f"; continue
        }
        $item=Get-Item -Force -LiteralPath $full
        if ($item.Length -gt 1MB -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){
            $problems+="Size or link $f";continue
        }
        $parent=$item.Directory
        while($parent -and $parent.FullName -ne $root){
            if($parent.Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Linked folder in $f"}
            $parent=$parent.Parent
        }
        $contents[$f]=[IO.File]::ReadAllBytes($full)
        if ($images.ContainsKey($f)){
            if ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($contents[$f])) -ne $images[$f]){$problems+="Image needs review $f"}
            continue
        }
        if ($f -notmatch $text){$problems+="Unreviewed file type $f";continue}
        $body=[Text.UTF8Encoding]::new($false,$true).GetString($contents[$f])
        if($f -match '\.(cs|csproj|props|xaml|ps1|py|yml|yaml)$' -and
           $body -cnotmatch '^(// |# |<!-- )SPDX-License-Identifier: MPL-2\.0( -->)?\r?\n'){
            $problems+="Missing MPL header in $f"
        }
        if ($body.Contains([char]0)) {$problems+="Binary data $f";continue}
        foreach($pattern in $sensitive){
            if($body -match $pattern){$problems+="Possible sensitive material in $f";break}
        }
    }
    if($problems.Count){$problems|ForEach-Object{Write-Warning $_};throw 'Source check failed'}
    Write-Host "Checked $($files.Count) source files. Manual review is still needed before publication."
    if($Snapshot){
        $null=New-Item -ItemType Directory -Path 'artifacts/review' -Force
        $target=Join-Path $root 'artifacts/review/chat-file-finder-source-review.zip'
        $output=[IO.File]::Open($target,[IO.FileMode]::Create,[IO.FileAccess]::Write)
        try {
            $zip=[IO.Compression.ZipArchive]::new($output,[IO.Compression.ZipArchiveMode]::Create)
            try {
                foreach($f in $files) {
                    $entry=$zip.CreateEntry($f)
                    $entry.LastWriteTime=[DateTimeOffset]::new(2000,1,1,0,0,0,[timespan]::Zero)
                    $stream=$entry.Open()
                    try{$stream.Write($contents[$f],0,$contents[$f].Length)}finally{$stream.Dispose()}
                }
            } finally {$zip.Dispose()}
        } finally {$output.Dispose()}
        Write-Output $target
    }
} finally {Pop-Location}
