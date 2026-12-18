# SPDX-License-Identifier: MPL-2.0
#requires -Version 7.2
# Run after package-local.ps1 on a Windows QA machine. The older EXE is only copied.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$PreviousExe)
$ErrorActionPreference='Stop'
$previous=(Get-Item -LiteralPath $PreviousExe).FullName
$old=(Get-Item -LiteralPath $previous).VersionInfo.ProductVersion.Split('+')[0]
if($old -notmatch '^\d+\.\d+\.\d+(-preview\.\d+)?$'){throw 'Expected a previous version of Chat File Finder'}
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    & ./scripts/package-local.ps1 -VerifyOnly
    $version=([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version
    $base=Join-Path $pwd "artifacts/release/chat-file-finder-$version"
    $qa=Join-Path $pwd ('artifacts/update-test/'+[guid]::NewGuid().ToString('N'))
    $runner=Join-Path $qa 'runner'
    Expand-Archive -LiteralPath "$base-source.zip" -DestinationPath "$qa/source"
    Expand-Archive -LiteralPath "$base-update.zip" -DestinationPath $runner
    # Exercise the new updater as the previous version against the actual candidate.
    dotnet publish "$qa/source/tests/Tests.csproj" -r win-x64 -c Release --no-self-contained -o $runner "-p:Version=$old" -v quiet
    if($LASTEXITCODE -ne 0){throw 'Test runner build failed'}
    $info=[Diagnostics.ProcessStartInfo]::new("$runner/Tests.exe")
    $info.UseShellExecute=$false
    $info.CreateNoWindow=$true
    $info.WorkingDirectory=$runner
    $info.RedirectStandardOutput=$true
    $info.StandardOutputEncoding=[Text.Encoding]::UTF8
    $info.RedirectStandardError=$true
    $info.ArgumentList.Add('--upgrade-test')
    $info.ArgumentList.Add($previous)
    $info.Environment['LOCALAPPDATA']=[IO.Directory]::CreateDirectory("$qa/profile/AppData/Local").FullName
    $info.Environment['USERPROFILE']="$qa/profile"
    $info.Environment['HOME']="$qa/profile"
    $info.Environment['CODEX_HOME']=[IO.Directory]::CreateDirectory("$qa/profile/codex").FullName
    foreach($name in 'MODELWATCH_INTEGRATED','MODELWATCH_STOCK_ROOT','CODEX_CLI_PATH','CODEX_SQLITE_HOME','RUST_LOG','LOG_FORMAT'){
        [void]$info.Environment.Remove($name)
    }
    foreach($name in 'ALL_PROXY','HTTPS_PROXY','HTTP_PROXY'){$info.Environment[$name]='http://127.0.0.1:1'}
    $info.Environment['NO_PROXY']='127.0.0.1,localhost'
    $proc=[Diagnostics.Process]::Start($info)
    try{
        $stdout=$proc.StandardOutput.ReadToEndAsync()
        $stderr=$proc.StandardError.ReadToEndAsync()
        $proc.WaitForExit()
        $stdout.GetAwaiter().GetResult()
        if($proc.ExitCode -ne 0 -or $stderr.GetAwaiter().GetResult().Length -gt 0){throw 'Local update QA failed'}
    }finally{$proc.Dispose()}
    Write-Output "PASS isolated HTTPS and offline update QA $old -> $version"
}finally{Pop-Location}
