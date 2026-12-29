# Tests the demo window through UI Automation, using the same names that Narrator reads.
# All drives are simulated. Screenshots are saved to the folder "pictures". Needs a signed-in desktop, so it runs in CI.
param([ValidateSet('light', 'dark', 'contrast')] [string] $Theme = 'light')
. "$PSScriptRoot\ui.ps1"

$env:DRIVEPREP_DEMO = '1'
$exe = Get-ChildItem src\DrivePrep\bin -Recurse -Filter DrivePrep.exe | Select-Object -First 1
$script:app = Start-Process $exe.FullName -PassThru
try {
    $script:window = Get-Window 'DrivePrep Demo'
    [Shot]::Front([IntPtr] $window.Current.NativeWindowHandle)

    'The list'
    Find-Named 'Untitled (E:)*' $Kinds::ListItem | Out-Null
    $lines = @(Find-All $window $Kinds::ListItem | ForEach-Object { $_.Current.Name })
    $lines | ForEach-Object { "    $_" }
    Test-That 'eight drives' ($lines.Count -eq 8)
    Test-That 'a Mac drive is unread, not empty' (@($lines -like 'No name, WD My Passport, Unread, 2 TB*').Count -eq 1)
    Test-That 'nothing is selected by itself' ([bool](Find-Named '8 drives' $Kinds::Text -OrNothing))
    Test-That 'Format is off' (-not (Find-Named 'Format' $Kinds::Button).Current.IsEnabled)
    Save-Picture 'start'

    'Selecting'
    Press (Find-Named 'Select all' $Kinds::CheckBox)
    Test-That 'all but the protected one' ([bool](Find-Named '7 of 8 selected' $Kinds::Text -OrNothing))
    Save-Picture 'selected'
    Press (Find-Named 'Select all' $Kinds::CheckBox)
    Press (Find-Named 'Select PROD_A' $Kinds::CheckBox)
    Press (Find-Named 'Select Untitled' $Kinds::CheckBox)
    Test-That 'a checkbox changes only its own drive' ([bool](Find-Named '2 of 8 selected' $Kinds::Text -OrNothing))

    'Format'
    Press (Find-Named 'Format' $Kinds::Button)
    $erase = Find-Named 'Erase 2 Drives' $Kinds::Button
    Save-Picture 'format'
    (Find-Named 'New name for Untitled' $Kinds::Edit).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('PROD_01_TOO_LONG')
    Test-That 'a name that is too long says so' ([bool](Find-Named '11 characters max' $Kinds::Text -OrNothing))
    Test-That 'and stops the erase' (-not (Find-Named 'Erase 2 Drives' $Kinds::Button).Current.IsEnabled)
    (Find-Named 'New name for Untitled' $Kinds::Edit).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('PROD_01')
    Press (Find-Named 'Number' $Kinds::Button)
    Test-That 'numbering' ((Find-Named 'New name for PROD_A' $Kinds::Edit).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -eq 'PROD_02')
    Press (Find-Named 'Folders' $Kinds::CheckBox)
    Save-Picture 'format-folders'
    Press (Find-Named 'Erase 2 Drives' $Kinds::Button)
    Start-Sleep -Milliseconds 900
    Save-Picture 'erasing'
    Test-That 'the first is ready' ([bool](Find-Named 'PROD_01 (E:)*Ready' $Kinds::ListItem -OrNothing))
    Test-That 'the second is ready' ([bool](Find-Named 'PROD_02 (F:)*Ready' $Kinds::ListItem -OrNothing))
    Test-That 'neither is selected any more' ([bool](Find-Named '8 drives' $Kinds::Text -OrNothing))

    'Speed test'
    Select-Line 'PROD_01 (E:)*'
    Press (Find-Named 'Speed Test' $Kinds::Button)
    Save-Picture 'sizes'
    Press (Find-Named '100 GB' $Kinds::MenuItem $A::RootElement)
    Start-Sleep -Seconds 3
    Save-Picture 'writing'
    Test-That 'it can be stopped' ([bool](Find-Named 'Stop PROD_01' $Kinds::Button -OrNothing))

    'Quitting while busy'
    [Shot]::Close([IntPtr] $window.Current.NativeWindowHandle)
    $keep = Find-Named 'Keep Going' $Kinds::Button
    Save-Picture 'quit'
    Press $keep
    Test-That 'the test went on' ([bool](Find-Named 'Write 372 megabytes per second, drops to 240' $Kinds::Text -seconds 20 -OrNothing))
    Save-Picture 'tested'

    'Protecting'
    Press (Find-Named 'Unprotect MY_FILES' $Kinds::Button)
    Find-Named 'Unprotect MY_FILES[?]' $Kinds::Text -OrNothing | Out-Null
    Save-Picture 'unprotect'
    Press (Find-Named 'Cancel' $Kinds::Button)
    Test-That 'it is still protected' ([bool](Find-Named 'MY_FILES (J:)*Protected' $Kinds::ListItem -OrNothing))

    'Mount and eject'
    Press (Find-Named 'Mount BACKUP' $Kinds::Button)
    Test-That 'the volume is mounted' (-not (Find-Named 'Mount BACKUP' $Kinds::Button -seconds 2 -OrNothing))
    Select-Line 'SHUTTLE (H:)*'
    Press (Find-Named 'Eject' $Kinds::Button)
    Test-That 'a drive in use says why' ([bool](Find-Named 'Still in use' $Kinds::Text -OrNothing))
    Press (Find-Named 'Remove test file from MASTER_B' $Kinds::Button)
    Save-Picture 'failed'

    'Folders and activity'
    Select-Line 'MASTER_B (G:)*'
    Press (Find-Named 'Folders' $Kinds::Button)
    $add = Find-Named 'Add to MASTER_B' $Kinds::Button $A::RootElement
    Save-Picture 'folders'
    Press $add
    Press (Find-Named 'More' $Kinds::Button)
    Press (Find-Named 'Activity' $Kinds::MenuItem $A::RootElement)
    $activity = Get-Window 'Activity Demo'
    $failed = Find-Named 'SHUTTLE*' $Kinds::ListItem $activity
    $failed.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Test-That 'the full error is there' ([bool](Find-Named 'DrivePrep 0.0.0*' $Kinds::Text $activity -OrNothing))
    Save-Picture 'activity' $activity
    (Find-Named 'Search' $Kinds::Edit $activity).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('Speed Test')
    Test-That 'searching leaves only what fits' (-not (Find-Named 'SHUTTLE*' $Kinds::ListItem $activity -seconds 1 -OrNothing) -and [bool](Find-Named 'PROD_01*' $Kinds::ListItem $activity -OrNothing))
    [Shot]::Close([IntPtr] $activity.Current.NativeWindowHandle)

    'Keyboard only'
    [Shot]::Front([IntPtr] $window.Current.NativeWindowHandle)
    (Find-Named 'PROD_01 (E:)*' $Kinds::ListItem).SetFocus()
    Send-Keys ' '
    Test-That 'space selects' ([bool](Find-Named '1 of 8 selected' $Kinds::Text -OrNothing))
    Send-Keys '+{DOWN}'
    Test-That 'Shift and an arrow select more' ([bool](Find-Named '2 of 8 selected' $Kinds::Text -OrNothing))
    Send-Keys '^a'
    Test-That 'Ctrl+A leaves the protected one' ([bool](Find-Named '7 of 8 selected' $Kinds::Text -OrNothing))
    Send-Keys '{HOME}'
    (Find-Named 'Format' $Kinds::Button).SetFocus()
    Send-Keys '{ENTER}'
    (Find-Named 'New name for PROD_01' $Kinds::Edit).SetFocus()
    Send-Keys '{ENTER}'
    Test-That 'Enter in a name erases nothing' ([bool](Find-Named 'Erase PROD_01' $Kinds::Button -seconds 2 -OrNothing))
    Send-Keys '{ESC}'
    Test-That 'Esc cancels' (-not (Find-Named 'Erase PROD_01' $Kinds::Button -seconds 1 -OrNothing))
    Press (Find-Named 'Rename PROD_01' $Kinds::Button)
    Send-Keys 'NOT_THIS{ESC}'
    Test-That 'Esc keeps the old name' ([bool](Find-Named 'PROD_01 (E:)*' $Kinds::ListItem -OrNothing))
    Press (Find-Named 'Rename PROD_01' $Kinds::Button)
    Send-Keys 'A_CAM{ENTER}'
    Test-That 'Enter keeps the new one' ([bool](Find-Named 'A_CAM (E:)*' $Kinds::ListItem -OrNothing))
    (Find-Named 'Unprotect MY_FILES' $Kinds::Button).SetFocus()
    Send-Keys '{ENTER}'
    Test-That 'Unprotect starts on Cancel' ((Get-Focused) -eq 'Cancel')
    Send-Keys '{ESC}'
    Save-Picture 'keyboard'
    Select-Line 'PROD_02 (F:)*'
    (Find-Named 'PROD_02 (F:)*' $Kinds::ListItem).SetFocus()
    Send-Keys '^e'
    Start-Sleep 3
    Test-That 'Ctrl+E ejects' (-not (Find-Named 'PROD_02 (F:)*' $Kinds::ListItem -seconds 1 -OrNothing))
    Save-Picture 'ejected'
    Send-Keys '^l'
    Test-That 'Ctrl+L opens Activity' ([bool](Get-Window 'Activity Demo' 8))

    'Quitting'
    [Shot]::Front([IntPtr] $window.Current.NativeWindowHandle)
    Select-Line 'A_CAM (E:)*'
    Press (Find-Named 'Speed Test' $Kinds::Button)
    Press (Find-Named '100 GB' $Kinds::MenuItem $A::RootElement)
    [Shot]::Close([IntPtr] $window.Current.NativeWindowHandle)
    Press (Find-Named 'Finish Up and Quit' $Kinds::Button)
    Test-That 'it closes, with the activity window' ($app.WaitForExit(8000))
    Test-That 'and ends well' ($app.ExitCode -eq 0)
}
catch {
    "  WRONG  $_"
    "$($_.InvocationInfo.PositionMessage)"
    $script:wrong++
    try { Save-Picture 'wrong' } catch { }
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = (Get-Date).AddMinutes(-5); Level = 2 } -ErrorAction SilentlyContinue |
        Where-Object Message -Match 'DrivePrep' | Select-Object -First 2 | ForEach-Object { $_.Message }
}
finally { if (-not $app.HasExited) { $app.Kill() } }
"$script:wrong wrong"
exit [int]($script:wrong -gt 0)
