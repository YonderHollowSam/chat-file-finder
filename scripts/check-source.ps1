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
        'docs/images/1-search-en.png'='588D4DB7A98138121759A4602AC061934B4729F43082B32183718A2D5214B215'
        'docs/images/2-preview-en.png'='F09AD7BCB6376CDA78765FE5A5AA31E6491D52206716F7AB82D8C519099C9709'
        'docs/images/3-trace-en.png'='17225226B8149CB1C4A00F96095FB1BE61E7907AD8B54357A5B68BCFC760DDCA'
        'docs/images/4-compare-en.png'='8E71E03CA6705291BFA7CC3C67B6E4CA708BB23AF0B5B9DE0855434266409F58'
        'docs/images/5-tasks-en.png'='0ECE64BBF331452B175A0E75FB1564FB090C5E03D810D2333AC6DBC2604BE150'
        'docs/images/6-pack-en.png'='7939C9DDB9CAF0832A9CC46089BB737F09A4E18753ED976E85620D80BF04A832'
        'docs/images/7-trends-en.png'='ACDDFB30E0DB69D0A27B21EAD6282B53BB041A6F7A6DC0F06B20DD707BCD3193'
        'docs/images/8-quota-en.png'='84A7F850070CE18912C47A450A9452F3E2600593AAF13BDFE67533E9B8849FC1'
        'docs/images/overview-en.gif'='56EF8B5050E3AADC28B208B4E532524F915052ED38D482D09A76B6A8F23AEF68'
        'docs/images/share-en.png'='6FD241638D67D770F9B2A417AC708C7F22E5C176D4FD6D7622DD8DA4E17D5D0B'
        'docs/images/1-search-zh.png'='0669950D8EA0C5EE1AA4B524F1B45878D690CEE065DA20564276A7B9B334C349'
        'docs/images/2-preview-zh.png'='F4DEC1D3EE9AF218ADD589E5072535374A5329B76D9C7D86768D5CADA56A597E'
        'docs/images/3-trace-zh.png'='BE4D3C06664CD2E8F7101CB34AD698C8E80C0D3F9CFD7CDCB90A199B41BCD6FD'
        'docs/images/4-compare-zh.png'='A66BD96FDCB7179D246C172486A4FD4495C4D39D5D6E70663266112F02DA3B52'
        'docs/images/5-tasks-zh.png'='CC838CF23CDF3EFA63A3CF647B92C7AE9500510490D4ACAA79BA47945346CE31'
        'docs/images/6-pack-zh.png'='BD044B0D1F9EE657CA89B87077CE1B18F4409D21AD0F31C54758EBF2D1E38898'
        'docs/images/7-trends-zh.png'='3326A70411B77D9E804B4B7C669A522E5FD634AECA47096A42CFF7779DCAEFAB'
        'docs/images/8-quota-zh.png'='E87A9AED850870A6DDF67D12E561AF3144C7A49DB3EFA9AC76EC165F5C4565E8'
        'docs/images/overview-zh.gif'='1C1492E967CC1B7F567A37A4D747959733C9FC1E1BA825ED61B78CDFF7297EDE'
        'docs/images/share-zh.png'='5B3B60FFCAFCAF9C585B1D45BC02E653C1DCC062B9069F1CC4959D3A37B6FBAD'
        'docs/images/usage-zh.png'='13BA98FCBE25D1364BD5042AD7EAFD27F77F3D93F27901367B1E608506777F92'
        'docs/images/usage-en.png'='FFEED86FABECFE5DCB6E0B11990266A4E47B0043C6C134B106357C417464BF5A'
        'docs/images/preview-zh.png'='77B54AA91085195F91AE97871713351B42CA42C1752C4C16AF20BDEDFA930701'
        'docs/images/preview-en.png'='5B2BC48C066F6B0E735A136FA3F4C4D521313EC5BD0BF09CCFF677F037E183CE'
        'docs/images/labels-zh.png'='D833817E796897556443E4B8A4AE4546A95F6BAE807EAE7AB48C01BECD2D9E86'
        'docs/images/labels-en.png'='99AD90216B9B935518DE8E027460D8C0E4A5CC8A116930F8DC170E995027108B'
        'docs/images/float-zh.png'='08F934BB4D50D376DDACF312EB27002F6E2BA820BD517445EF552F8B25AB9F33'
        'docs/images/float-en.png'='FE2F60F4D2E245AB87E175EAB4DAAE28889554BC3C8E21CA17D552CB120F0BC8'
        'docs/images/find-zh.png'='A136B7C218A5DCD8748A005F626DBB0528A9C18DA1EC12321BBFB4510D51BC92'
        'docs/images/find-en.png'='645EBC5F441A1B0DCC6F90299595C4ADF351F8C1485C300B9D43168BBDB11B6B'
        'docs/images/download-en.svg'='78B8BA408AC6701654D1CF1A92D74C10A70226F1514AE68F6E7FEAB999526A8E'
        'docs/images/download.svg'='D802416FA0BB3CED8324086235C80D13AF23035547EADFC32D37A5A699B30BE0'
        'docs/images/tour-en.gif'='27754A20668EE939987391EC5F44224C760EA08E65FD6B3914B0E37868F1BC5D'
        'docs/images/tour.gif'='8F70A44FC4ABEDFEBE7B448CE51CC1C49D7234F7F2D4682239FBE056309A20DF'
        'src/Desktop/Graphite.ico'='26DAA949389EC6B16E74948150FE8E93F1C7A96B09866247BBE7219E75CE586D'
        'src/Desktop/Graphite.png'='068C2949887295B4147F51815B34A025AC421764401CDAB688F502510167844C'
        'docs/images/launcher.png'='B659221556C8C3C3477C9A16DFF6AF19E12E78C594065CDC67890C6F34ED0409'
        'docs/images/launcher-en.png'='D8B5E6CE8FD38E1CBC86017885B7CC18C78B01E4CC23C48F5F4D2F930990A191'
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
        # Only these four hash-pinned demos may exceed the normal per-file limit.
        $maxBytes=if ($f -cin @('docs/images/tour.gif','docs/images/tour-en.gif','docs/images/overview-en.gif','docs/images/overview-zh.gif') -and $images.ContainsKey($f)) {6MB} else {1MB}
        if ($item.Length -gt $maxBytes -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){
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
