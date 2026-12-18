# SPDX-License-Identifier: MPL-2.0
#requires -Version 7.2
# A read-only check. Never stage, create a commit, reach a remote or print an identity.
[CmdletBinding()]
param([switch]$RequireStaged)
$ErrorActionPreference='Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try{
    if(!(Test-Path -LiteralPath '.git')){throw 'Run from the dedicated Git worktree'}
    & ./scripts/check-source.ps1
    $errors=@()
    $history=git rev-list --count --all
    if($LASTEXITCODE -ne 0 -or $history -ne '0'){$errors+='Existing history requires a separate audit.'}
    $paths=@(Get-Content scripts/source-files.txt)
    $staged=@(git -c core.quotepath=false ls-files --cached)
    if($LASTEXITCODE){throw 'Unable to enumerate the index'}
    if($staged.Count -gt 0){
        if(Compare-Object -ReferenceObject $paths -DifferenceObject $staged -CaseSensitive){$errors+='Index differs from approved paths.'}
        git diff --quiet --no-ext-diff --no-textconv --
        if($LASTEXITCODE -ne 0){$errors+='Index differs from reviewed working files.'}
        $modes=git ls-files --stage
        if($LASTEXITCODE -ne 0 -or ($modes -notmatch '^100(644|755) [a-f0-9]{40,64} 0\s')){$errors+='Invalid mode, symlink or conflict in index.'}
    }elseif($RequireStaged){$errors+='No staged files.'}
    foreach($role in 'AUTHOR','COMMITTER'){
        $who=git var "GIT_$($role)_IDENT" 2>$null
        if($LASTEXITCODE -ne 0 -or $who -notmatch ' <[^<>@\s]+@users\.noreply\.github\.com> [0-9]+ [+-][0-9]{4}$'){
            $errors+="Review the $role identity: GitHub noreply email not confirmed."
        }
    }
    Write-Output "Reviewed files=$($paths.Count), staged=$($staged.Count), commits=$history"
    if($errors.Count){throw ($errors -join ' ')}
    Write-Output 'Noreply email pattern checked. Review displayed author name privately before committing.'
}finally{Pop-Location}
