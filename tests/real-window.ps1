# Tests the app and the helper on a virtual disk. The disk is erased, so this only runs in CI, where the
# runner is discarded afterwards.
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') { 'This only runs on a GitHub-hosted runner.'; exit 3 }
$Theme = 'real'
. "$PSScriptRoot\ui.ps1"

$file = "$env:RUNNER_TEMP\driveprep.vhdx"
function Invoke-Diskpart([string[]] $lines) {
    $said = $lines | diskpart
    if ($LASTEXITCODE -ne 0) { throw ($said -join "`n") }
}
function Get-Made { Get-Disk | Where-Object Location -eq $file }
function Get-Name([string] $edit) { (Find-Named $edit $Kinds::Edit).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern) }
function Select-Drive([string] $name) {
    if (-not (Test-Selected "$name*")) { Press (Find-Named "Select $name" $Kinds::CheckBox) }
}

$env:DRIVEPREP_DEMO = $null
Invoke-Diskpart "create vdisk file=""$file"" maximum=7000 type=expandable", "select vdisk file=""$file""", 'attach vdisk'
$exe = Get-ChildItem src\DrivePrep\bin -Recurse -Filter DrivePrep.exe | Select-Object -First 1
$script:app = Start-Process $exe.FullName -PassThru
try {
    $script:window = Get-Window 'DrivePrep'
    [Shot]::Front([IntPtr] $window.Current.NativeWindowHandle)

    'A blank disk'
    $line = (Find-Named '*Virtual Disk*' $Kinds::ListItem -seconds 20).Current.Name
    "    $line"
    Test-That 'it is the only drive listed' (@(Find-All $window $Kinds::ListItem).Count -eq 1)
    Test-That 'it is unread, not empty' ($line -like '*Unread*' -and $line -notlike '*Empty*')
    Save-Picture 'blank'

    'Format'
    Press (Find-Named 'Select Msft Virtual Disk' $Kinds::CheckBox)
    Press (Find-Named 'Format' $Kinds::Button)
    Find-Named 'Erase Msft Virtual Disk' $Kinds::Button | Out-Null
    (Get-Name 'New name for Msft Virtual Disk').SetValue('PROD_01')
    Press (Find-Named 'Format' $Kinds::ComboBox)
    (Find-Named 'NTFS' $Kinds::ListItem $A::RootElement).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 400
    Press (Find-Named 'Folders' $Kinds::CheckBox)
    Save-Picture 'format'
    Press (Find-Named 'Erase Msft Virtual Disk' $Kinds::Button)
    $ready = Find-Named 'PROD_01 (*Ready' $Kinds::ListItem -seconds 60 -OrNothing
    Save-Picture 'ready'
    Test-That 'the window says it is ready' ([bool] $ready)
    $volume = Get-Made | Get-Partition | Get-Volume | Where-Object FileSystemLabel -eq 'PROD_01'
    Test-That 'Windows says so too' ($volume.FileSystem -eq 'NTFS')
    $root = "$($volume.DriveLetter):\"
    Test-That 'indexing is off' ((Get-Item $root -Force).Attributes -band [IO.FileAttributes]::NotContentIndexed)
    Test-That 'the folders are there' ((Test-Path "$($root)Footage") -and (Test-Path "$($root)Audio"))
    Test-That 'the helper has ended' (-not (Get-Process DrivePrep.Helper -ErrorAction SilentlyContinue))

    'Files that arrive'
    [IO.File]::WriteAllBytes("$($root)Footage\A001.mov", (New-Object byte[] 200MB))
    Test-That 'it no longer says Ready' ([bool](Find-Named 'PROD_01 (*MB of*' $Kinds::ListItem -seconds 15 -OrNothing) -and -not (Find-Named 'PROD_01 (*Ready' $Kinds::ListItem -seconds 1 -OrNothing))

    'Rename'
    Press (Find-Named 'Rename PROD_01' $Kinds::Button)
    Send-Keys 'A_CAM{ENTER}'
    Test-That 'the window has the new name' ([bool](Find-Named 'A_CAM (*' $Kinds::ListItem -seconds 20 -OrNothing))
    Start-Sleep 2
    Test-That 'the drive has it' ((Get-Volume $volume.DriveLetter).FileSystemLabel -eq 'A_CAM')

    'Protected'
    Select-Drive 'A_CAM'
    Press (Find-Named 'Protect' $Kinds::Button)
    Test-That 'it is locked' ([bool](Find-Named 'A_CAM (*Protected' $Kinds::ListItem -OrNothing))
    Test-That 'and Format is off' (-not (Find-Named 'Format' $Kinds::Button).Current.IsEnabled)
    Save-Picture 'protected'
    Press (Find-Named 'Unprotect A_CAM' $Kinds::Button)
    Press (@(Find-All $window $Kinds::Button | Where-Object { $_.Current.Name -eq 'Unprotect' })[-1])   # the toolbar has one too
    Test-That 'and free again' (-not (Find-Named 'A_CAM (*Protected' $Kinds::ListItem -seconds 1 -OrNothing))

    'In use'
    $open = [IO.File]::OpenRead("$($root)Footage\A001.mov")
    Select-Drive 'A_CAM'
    Press (Find-Named 'Format' $Kinds::Button)
    (Get-Name 'New name for A_CAM').SetValue('LOST')
    Press (Find-Named 'Erase A_CAM' $Kinds::Button)
    Test-That 'a drive in use is not erased' ([bool](Find-Named 'Still in use' $Kinds::Text -seconds 40 -OrNothing))
    Save-Picture 'in-use'
    $open.Close()
    Test-That 'and its files are there' (Test-Path "$($root)Footage\A001.mov")

    'Speed test'
    Select-Drive 'A_CAM'
    Press (Find-Named 'Speed Test' $Kinds::Button)
    Press (Find-Named '5 GB' $Kinds::MenuItem $A::RootElement)
    Start-Sleep 3
    Test-That 'the PC stays awake meanwhile' ([bool](powercfg /requests | Select-String 'DrivePrep.exe' -SimpleMatch))
    Save-Picture 'speed'
    $until = (Get-Date).AddSeconds(200)
    while ((Find-Named 'Stop A_CAM' $Kinds::Button -seconds 1 -OrNothing) -and (Get-Date) -lt $until) { Start-Sleep 1 }
    Test-That 'it measures writing' ([bool](Find-Named 'Write * megabytes per second*' $Kinds::Text -seconds 5 -OrNothing))
    Test-That 'and reading' ([bool](Find-Named 'Read * megabytes per second*' $Kinds::Text -seconds 5 -OrNothing))
    Test-That 'and leaves nothing behind' (-not (Get-ChildItem $root -Force -Filter '.driveprep*'))
    Test-That 'and the PC may sleep again' (-not (powercfg /requests | Select-String 'DrivePrep.exe' -SimpleMatch))
    Save-Picture 'tested'

    'Unplugged and back'
    Select-Drive 'A_CAM'
    Invoke-Diskpart "select vdisk file=""$file""", 'detach vdisk'
    Test-That 'it leaves the list' ([bool](Find-Named 'No drives' $Kinds::Text -seconds 15 -OrNothing))
    Invoke-Diskpart "select vdisk file=""$file""", 'attach vdisk'
    Test-That 'it comes back' ([bool](Find-Named 'A_CAM (*' $Kinds::ListItem -seconds 15 -OrNothing))
    Test-That 'and is not selected' ([bool](Find-Named '1 drive' $Kinds::Text -OrNothing))

    'Unplugged during a speed test'
    Select-Drive 'A_CAM'
    Press (Find-Named 'Speed Test' $Kinds::Button)
    Press (Find-Named '5 GB' $Kinds::MenuItem $A::RootElement)
    Start-Sleep 3
    Invoke-Diskpart "select vdisk file=""$file""", 'detach vdisk'
    Test-That 'it leaves the list again' ([bool](Find-Named 'No drives' $Kinds::Text -seconds 30 -OrNothing))
    Invoke-Diskpart "select vdisk file=""$file""", 'attach vdisk'
    $rest = Find-Named 'Remove test file from A_CAM' $Kinds::Button -seconds 15 -OrNothing
    Test-That 'the file it left is shown' ([bool] $rest)
    Press $rest
    Start-Sleep 2
    Test-That 'and goes when asked' (-not (Get-ChildItem $root -Force -Filter '.driveprep*'))

    'Mount'
    Get-Made | Get-Partition | Where-Object DriveLetter | ForEach-Object { Remove-PartitionAccessPath -InputObject $_ -AccessPath "$($_.DriveLetter):\" }
    Test-That 'it says Not mounted' ([bool](Find-Named '*Not mounted' $Kinds::ListItem -seconds 15 -OrNothing))
    Save-Picture 'not-mounted'
    Press (Find-Named 'Mount *' $Kinds::Button)
    Test-That 'it has a letter again' ([bool](Find-Named 'A_CAM (?:)*' $Kinds::ListItem -seconds 30 -OrNothing))

    # From here on, Windows tells the app nothing by itself. It looks again when its window comes to the front.
    'Activity'
    Press (Find-Named 'More' $Kinds::Button)
    Press (Find-Named 'Activity' $Kinds::MenuItem $A::RootElement)
    $activity = Get-Window 'Activity'
    Find-All $activity $Kinds::ListItem | ForEach-Object { "    $($_.Current.Name)" }
    Save-Picture 'activity' $activity
    'Indexing and folders by themselves'
    $root = "$((Get-Made | Get-Partition | Where-Object DriveLetter).DriveLetter):\"
    Remove-Item "${root}Audio"
    attrib -I $root
    function Show-Again { [Shot]::Front([IntPtr] $activity.Current.NativeWindowHandle); Start-Sleep 1; [Shot]::Front([IntPtr] $window.Current.NativeWindowHandle); Start-Sleep 2 }
    Show-Again
    Select-Drive 'A_CAM'
    Press (Find-Named 'Indexing Off' $Kinds::Button)
    Start-Sleep 8
    Test-That 'indexing is off' ([bool]((Get-Item $root -Force).Attributes -band [IO.FileAttributes]::NotContentIndexed))
    Press (Find-Named 'Folders' $Kinds::Button)
    Press (Find-Named 'Add to A_CAM' $Kinds::Button $A::RootElement)
    Start-Sleep 2
    Test-That 'the missing folder is there' (Test-Path "${root}Audio")

    'exFAT'
    Select-Drive 'A_CAM'
    Press (Find-Named 'Format' $Kinds::Button)
    (Get-Name 'New name for A_CAM').SetValue('B_CAM')
    Press (Find-Named 'Format' $Kinds::ComboBox)
    (Find-Named 'exFAT' $Kinds::ListItem $A::RootElement).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 400
    Press (Find-Named 'Erase A_CAM' $Kinds::Button)
    Test-That 'the window says it is ready' ([bool](Find-Named 'B_CAM (*Ready' $Kinds::ListItem -seconds 60 -OrNothing))
    $volume = Get-Made | Get-Partition | Where-Object DriveLetter | Get-Volume
    Test-That 'Windows says so too' ($volume.FileSystemType -eq 'exFAT' -and $volume.FileSystemLabel -eq 'B_CAM')
    Test-That 'with its folders' (-not (Compare-Object @(Get-ChildItem "$($volume.DriveLetter):\" -Directory).Name @('Audio', 'Footage', 'Reports')))
    Save-Picture 'exfat'

    'A protected list that cannot be read'
    $list = "$env:ProgramData\DrivePrep\protected-drives.json"
    $good = [IO.File]::ReadAllBytes($list)
    [IO.File]::WriteAllText($list, '{ broken')
    Show-Again
    Test-That 'the window says so' ([bool](Find-Named '*read the protected list. All drives are locked.' $Kinds::Text -OrNothing))
    Test-That 'and the drive is locked' ([bool](Find-Named 'B_CAM (*Protected' $Kinds::ListItem -OrNothing))
    Save-Picture 'broken-list'
    Test-That 'and the file is left as it was' ([IO.File]::ReadAllText($list) -eq '{ broken')
    [IO.File]::WriteAllBytes($list, $good)
    Show-Again
    Test-That 'and free once it can be read' (-not (Find-Named 'B_CAM (*Protected' $Kinds::ListItem -seconds 1 -OrNothing))

    'Quitting'
    Test-That 'everything was saved' ((Get-Content "$env:LOCALAPPDATA\DrivePrep\activity.jsonl").Count -ge 5)

    [Shot]::Close([IntPtr] $window.Current.NativeWindowHandle)
    Test-That 'it closes' ($app.WaitForExit(8000))
    Test-That 'and ends well' ($app.ExitCode -eq 0)
}
catch {
    "  WRONG  $_"
    "$($_.InvocationInfo.PositionMessage)"
    $script:wrong++
    try { Save-Picture 'wrong' } catch { }
    try { Find-All $window $Kinds::ListItem | ForEach-Object { "    $($_.Current.Name)" } } catch { }
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = (Get-Date).AddMinutes(-10); Level = 2 } -ErrorAction SilentlyContinue |
        Where-Object Message -Match 'DrivePrep' | Select-Object -First 2 | ForEach-Object { $_.Message }
}
finally {
    if (-not $app.HasExited) { $app.Kill() }
    Get-Content "$env:LOCALAPPDATA\DrivePrep\activity.jsonl" -ErrorAction SilentlyContinue
    try { Invoke-Diskpart "select vdisk file=""$file""", 'detach vdisk' } catch { }
}
"$script:wrong wrong"
exit [int]($script:wrong -gt 0)
