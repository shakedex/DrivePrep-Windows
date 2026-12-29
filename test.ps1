# Builds everything and runs the unit tests. Drives are simulated and files go to a temporary folder.
# Refuses on any computer that isn't marked for testing, except a GitHub-hosted runner.
# Arguments go to every test program, for example: ./test.ps1 -class PrepKit.Tests.DriveTests
# The programs are run directly: `dotnet test` waits forever for one that refuses to start.
Set-Location $PSScriptRoot
$env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'
dotnet build DrivePrep.slnx -v quiet -nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$failed = 0
$programs = @(Get-ChildItem tests -Directory | ForEach-Object { Get-ChildItem "$($_.FullName)\bin\Debug" -Recurse -Filter "$($_.Name).dll" })
if ($programs.Count -eq 0) { 'No tests were found.'; exit 1 }
# Runs in parallel: each has its own simulated drives and temporary folders.
$runs = foreach ($program in $programs) {
    $log = [IO.Path]::GetTempFileName()
    $words = @('exec', "`"$($program.FullName)`"", '-noColor', '-noLogo') + $args
    $run = Start-Process dotnet $words -NoNewWindow -PassThru -RedirectStandardOutput $log -RedirectStandardError "$log.err"
    $null = $run.Handle   # or its exit code is lost
    @{ Run = $run; Log = $log }
}
foreach ($one in $runs) {
    $one.Run.WaitForExit()
    Get-Content $one.Log, "$($one.Log).err" -Encoding utf8
    Remove-Item $one.Log, "$($one.Log).err"
    if ($one.Run.ExitCode -ne 0) { $failed = $one.Run.ExitCode }
}
exit $failed
