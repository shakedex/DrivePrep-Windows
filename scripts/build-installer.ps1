# Builds the released app and its installer: DrivePrep-<version>.exe in the folder -Out.
# Tests give their own update feed and key. The app is built, never started.
param(
    [Parameter(Mandatory)] [ValidatePattern('^20\d\d\.([1-9]|1[0-2])\.(0|[1-9]\d*)$')] [string] $Version,
    [string] $Out = 'dist',
    [string] $UpdateFeed, [string] $UpdateKey
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Set-Location "$PSScriptRoot\.."
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
$files = "$Out\files-$Version"
if (Test-Path $files) { Remove-Item $files -Recurse }

$options = @('-c', 'Release', '-r', 'win-x64', '--self-contained', "-p:Version=$Version", '-p:DebugType=none', '-o', $files, '-v', 'quiet', '-nologo')
if ($UpdateFeed) { $options += "-p:UpdateFeed=$UpdateFeed" }
if ($UpdateKey) { $options += "-p:UpdateKey=$UpdateKey" }
foreach ($project in 'src\DrivePrep', 'src\DrivePrep.Helper') {
    dotnet publish $project @options
    if ($LASTEXITCODE -ne 0) { throw "$project wasn't built" }
}
Copy-Item LICENSE, installer\Notices.txt $files
foreach ($file in 'DrivePrep.exe', 'DrivePrep.Helper.exe', 'DrivePrep.pri', 'MainWindow.xbf', 'Assets\DrivePrep.ico', 'WinSparkle.dll', 'coreclr.dll') {
    if (-not (Test-Path "$files\$file")) { throw "The app lacks $file" }
}
foreach ($file in 'DrivePrep.exe', 'DrivePrep.dll', 'DrivePrep.Helper.exe', 'DrivePrep.Helper.dll', 'PrepKit.dll', 'PrepKit.Disk.dll') {
    if ((Get-Item "$files\$file").VersionInfo.FileVersion -notlike "$Version*") { throw "$file isn't version $Version" }
}

# Inno Setup, exactly this package
$tool = "$Out\tools\innosetup-7.1.1"
if (-not (Test-Path "$tool\tools\ISCC.exe")) {
    New-Item -ItemType Directory -Force "$Out\tools" | Out-Null
    Invoke-WebRequest 'https://api.nuget.org/v3-flatcontainer/tools.innosetup/7.1.1/tools.innosetup.7.1.1.nupkg' -OutFile "$tool.zip" -UseBasicParsing
    if ((Get-FileHash "$tool.zip").Hash -ne '116CC1548C861F2F9BB9AEF9B3017ED834E49804B6435853A8B6BA2E8F76BA67') { throw 'This is not the Inno Setup it should be' }
    Expand-Archive "$tool.zip" $tool
}
& "$tool\tools\ISCC.exe" /Qp "/DVersion=$Version" "/DFiles=$files" "/DOut=$Out" installer\DrivePrep.iss
if ($LASTEXITCODE -ne 0) { throw "The installer wasn't made" }
"$Out\DrivePrep-$Version.exe"
