# Marks this virtual machine for testing DrivePrep. Tests and development builds run nowhere else.
# Only the drives whose serials are listed may be erased by tests on real drives.
#Requires -RunAsAdministrator
param([string[]]$ErasableSerials = @(), [switch]$Yes)
$ErrorActionPreference = 'Stop'

$computer = Get-CimInstance Win32_ComputerSystem
$isVirtual = "$($computer.Manufacturer) $($computer.Model)" -match '^(QEMU|VMware|innotek|Xen|Parallels)|^Microsoft Corporation Virtual Machine$'
if (-not $isVirtual) { throw 'This is not a virtual machine.' }

"Computer: $($computer.Name)"
"Drives that tests may erase: $(if ($ErasableSerials) { $ErasableSerials -join ', ' } else { 'none' })"
if (-not $Yes -and (Read-Host 'Mark it for testing? Type yes') -ne 'yes') { 'Nothing was changed.'; exit 1 }

$folder = Join-Path $env:ProgramData 'DrivePrep-Test'
New-Item -ItemType Directory -Force $folder | Out-Null
# Administrators and the system may write, everyone else may only read.
icacls $folder /inheritance:r /grant '*S-1-5-32-544:(OI)(CI)F' /grant '*S-1-5-18:(OI)(CI)F' /grant '*S-1-5-32-545:(OI)(CI)RX' | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'The folder could not be protected.' }

$mark = [ordered]@{
    machine  = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Cryptography').MachineGuid
    erasable = [string[]]$ErasableSerials
}
[IO.File]::WriteAllText((Join-Path $folder 'mark.json'), (ConvertTo-Json $mark -Compress))
'Marked.'
