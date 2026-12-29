# Tests installing, updating from a local feed and uninstalling, and that invalid installers and feeds are rejected.
# Changes system-wide settings, so it only runs in CI. Accesses no drive.
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') { 'This only runs on a GitHub-hosted runner.'; exit 3 }
$Theme = 'installer'
. "$PSScriptRoot\ui.ps1"

$old, $new, $port = '2026.1.0', '2026.1.1', 8793
$work = "$env:RUNNER_TEMP\installer"
$served = "$work\served"
New-Item -ItemType Directory -Force $served | Out-Null
dotnet restore src\DrivePrep -v quiet
$sparkle = Get-ChildItem "$env:USERPROFILE\.nuget\packages\winsparkle" -Recurse -Filter winsparkle-tool.exe | Select-Object -First 1
$key = "$work\test.key"
$public = (& $sparkle.FullName generate-key --file $key | Select-String 'Public key: (\S+)').Matches[0].Groups[1].Value
foreach ($version in $old, $new) { ./scripts/build-installer.ps1 -Version $version -Out "$work\built" -UpdateFeed "http://localhost:$port/appcast.xml" -UpdateKey $public }

$program = "$env:ProgramFiles\DrivePrep\DrivePrep.exe"
$list = "$env:ProgramData\DrivePrep\protected-drives.json"
$entry = 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{7B6E1C1D-6C2B-4B7E-9A35-0D1D3B0F6A52}_is1'
function Get-Installed { if (Test-Path $program) { (Get-Item $program).VersionInfo.ProductVersion -replace '\+.*' } }
function Invoke-Setup([string] $version, [string[]] $more = @()) {
    (Start-Process "$work\built\DrivePrep-$version.exe" (@('/VERYSILENT', '/SUPPRESSMSGBOXES', '/SP-') + $more) -PassThru -Wait).ExitCode
}
function Set-Feed([string] $signature) {
    ./scripts/feed.ps1 -Version $new -Installer "$served\update.exe" -Url "http://localhost:$port/update.exe" -Signature $signature -Notes "**Better:**`n- One & two`n- <Three>" -Out "$served\appcast.xml"
}
# Presses Check for Updates and then Install, and returns the update window.
function Invoke-Update {
    Press (Find-Named 'More' $Kinds::Button)
    Press (Find-Named 'Check for Updates' $Kinds::MenuItem $A::RootElement)
    $sparkleWindow = Get-Window 'Software Update'
    Find-Control 'Install update' $sparkleWindow -seconds 30 | Out-Null
    Save-Picture 'update' $sparkleWindow
    Press-Control 'Install update' $sparkleWindow
    $sparkleWindow
}

$server = $null
try {
    'Installing'
    Test-That 'no other folder is accepted' ((Invoke-Setup $old @("/DIR=$work\elsewhere")) -ne 0 -and -not (Test-Path "$work\elsewhere"))
    Test-That 'it installs' ((Invoke-Setup $old) -eq 0)
    Test-That 'into Program Files' ((Get-Installed) -eq $old)
    Test-That 'with a Start menu entry' (Test-Path "$env:ProgramData\Microsoft\Windows\Start Menu\Programs\DrivePrep.lnk")
    Test-That 'and Windows knows the version' ((Get-ItemProperty $entry).DisplayVersion -eq $old)
    foreach ($file in 'DrivePrep.exe', 'DrivePrep.Helper.exe') {
        Test-That "nobody without permission can change $file" (-not ((Get-Acl "$env:ProgramFiles\DrivePrep\$file").Access | Where-Object { $_.IdentityReference -match 'Users|Everyone' -and $_.FileSystemRights -match 'Write|Modify|FullControl' }))
    }

    'Opening'
    $server = Start-Process python '-m', 'http.server', $port, '--bind', '127.0.0.1', '--directory', $served -PassThru -WindowStyle Hidden
    $env:DRIVEPREP_DEMO = $null
    $script:app = Start-Process $program -PassThru
    $script:window = Get-Window 'DrivePrep'
    [Shot]::Front([IntPtr] $window.Current.NativeWindowHandle)
    Test-That 'no drive of this computer is listed' ([bool](Find-Named 'No drives' $Kinds::Text -seconds 20 -OrNothing))
    Save-Picture 'installed'
    $second = Start-Process $program -PassThru
    Test-That 'opening it again opens no second one' ($second.WaitForExit(15000) -and @(Get-Process DrivePrep).Count -eq 1)
    Test-That 'it is not replaced while it is open' ((Invoke-Setup $new) -ne 0 -and (Get-Installed) -eq $old)

    'An installer that was changed'
    Copy-Item "$work\built\DrivePrep-$new.exe" "$served\update.exe"
    $signature = (& $sparkle.FullName sign --private-key-file $key "$served\update.exe" | Out-String).Trim()
    "    signature: $($signature.Length) characters"
    Add-Content "$served\update.exe" 'x' -Encoding ascii
    Set-Feed $signature
    $said = Invoke-Update
    Test-That 'it is refused' ([bool](Find-Control 'The update is improperly signed.' $said -seconds 60 -OrNothing))
    Save-Picture 'changed' $said
    Press-Control 'Cancel' $said
    Test-That 'and nothing was installed' ((Get-Installed) -eq $old)

    'An installer without a signature'
    Copy-Item "$work\built\DrivePrep-$new.exe" "$served\update.exe" -Force
    Set-Feed ''
    $said = Invoke-Update
    Test-That 'it is refused' ([bool](Find-Control 'The update is improperly signed.' $said -seconds 60 -OrNothing))
    Press-Control 'Cancel' $said
    Test-That 'and nothing was installed' ((Get-Installed) -eq $old)

    'A real update'
    Set-Feed $signature
    $said = Invoke-Update
    Find-Control 'Ready to install.' $said -seconds 60 | Out-Null
    Save-Picture 'ready' $said
    Test-That 'it asks before it installs' ((Get-Installed) -eq $old -and -not $script:app.HasExited)
    Press-Control 'Install update' $said
    Test-That 'the old one quits' ($script:app.WaitForExit(20000))
    $until = (Get-Date).AddSeconds(90)
    while ((Get-Date) -lt $until -and -not ((Get-Installed) -eq $new -and (Get-Process DrivePrep -ErrorAction SilentlyContinue))) { Start-Sleep -Milliseconds 500 }
    Test-That 'the new one is installed' ((Get-Installed) -eq $new)
    $script:app = Get-Process DrivePrep | Select-Object -First 1
    $script:window = Get-Window 'DrivePrep'
    Test-That 'and opens by itself' ([bool](Find-Named 'No drives' $Kinds::Text -seconds 20 -OrNothing))
    Save-Picture 'updated'
    [Shot]::Close([IntPtr] $window.Current.NativeWindowHandle)
    Test-That 'it closes' ($script:app.WaitForExit(10000))

    'An older installer'
    Test-That 'it is refused' ((Invoke-Setup $old) -ne 0 -and (Get-Installed) -eq $new)
    Test-That 'the same one can repair it' ((Invoke-Setup $new) -eq 0 -and (Get-Installed) -eq $new)

    'Uninstalling'
    New-Item -ItemType Directory -Force (Split-Path $list) | Out-Null
    if (-not (Test-Path $list)) { '[]' | Set-Content $list }
    $before = (Get-FileHash $list).Hash
    $remove = Start-Process (Get-ItemProperty $entry).UninstallString.Trim('"') '/VERYSILENT', '/SUPPRESSMSGBOXES' -PassThru -Wait
    Start-Sleep 3
    Test-That 'the app is gone' (-not (Test-Path $program) -and -not (Test-Path $entry))
    "    left in its folder: $(@(Get-ChildItem "$env:ProgramFiles\DrivePrep" -Recurse -ErrorAction SilentlyContinue).Count)"
    Test-That 'the protected drives stay' ((Get-FileHash $list).Hash -eq $before)
}
catch {
    "  WRONG  $_"
    "$($_.InvocationInfo.PositionMessage)"
    $script:wrong++
    foreach ($title in 'Software Update', 'DrivePrep', 'Setup') {
        try {
            $seen = $A::RootElement.FindFirst($Tree::Children, (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $title)))
            if ($seen) { [Shot]::Texts([IntPtr] $seen.Current.NativeWindowHandle) | ForEach-Object { "    $title | $_" }; Find-All $seen $Kinds::Text | ForEach-Object { "    $title | $($_.Current.Name)" }; Save-Picture "wrong-$($title.Replace(' ', ''))" $seen }
        } catch { }
    }
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = (Get-Date).AddMinutes(-10); Level = 2 } -ErrorAction SilentlyContinue |
        Where-Object Message -Match 'DrivePrep' | Select-Object -First 2 | ForEach-Object { $_.Message }
}
finally {
    Get-Process DrivePrep -ErrorAction SilentlyContinue | Stop-Process -Force
    if ($server) { Stop-Process $server -Force }
}
"$script:wrong wrong"
exit [int]($script:wrong -gt 0)
