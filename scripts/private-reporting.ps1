# SPDX-License-Identifier: MPL-2.0
#requires -Version 7.2
# Explicit maintenance tool. No API call without -Check or -Enable.
[CmdletBinding(SupportsShouldProcess,ConfirmImpact='High')]
param(
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9][A-Za-z0-9._-]{0,99}$')]
    [string]$Repository,
    [switch]$Check,
    [switch]$Enable
)
$ErrorActionPreference='Stop'
if($Check -and $Enable){throw 'Choose Check or Enable'}
if(!$Check -and !$Enable){
    Write-Output 'Offline only. Once a public repository exists, use -Repository owner/repo -Check or -Enable.'
    return
}
if(!$Repository){throw 'An explicit owner/repository is required'}
$endpoint="repos/$Repository/private-vulnerability-reporting"
if($WhatIfPreference){
    Write-Output "Offline preview. Target github.com/$Repository. Check visibility, verify private reporting state."
    if($Enable){Write-Output "If disabled, request PUT $endpoint and verify by GET."}
    return
}
$gh=(Get-Command gh -CommandType Application -ErrorAction Stop|Select-Object -First 1).Source
function Invoke-ReportingApi([string]$Verb,[string]$Path){
    $result=& $gh api --hostname github.com --method $Verb -H 'Accept: application/vnd.github+json' $Path 2>$null
    if($LASTEXITCODE -ne 0){throw 'GitHub API call failed. Check the repository and permissions.'}
    if($Verb -eq 'GET'){return ($result -join [Environment]::NewLine | ConvertFrom-Json)}
}
$repo=Invoke-ReportingApi GET "repos/$Repository"
if($repo.full_name -ne $Repository -or $repo.visibility -ne 'public' -or $repo.archived){
    throw 'Expected this exact public, non-archived repository'
}
function Read-ReportingState {
    $result=Invoke-ReportingApi GET $endpoint
    if($result.enabled -isnot [bool]){throw 'Unexpected API response'}
    return $result.enabled
}
$enabled=Read-ReportingState
if(!$enabled -and $Enable -and $PSCmdlet.ShouldProcess("github.com/$Repository","Enable private vulnerability reporting")){
    Invoke-ReportingApi PUT $endpoint
    $enabled=Read-ReportingState
}
if(!$enabled){throw 'Private vulnerability reporting is not enabled'}
Write-Output "Enabled. Check the reporter view and notifications before publicizing https://github.com/$Repository/security/advisories/new"
