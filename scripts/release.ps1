# Signs the installer CI built for this commit, writes the update feed, and checks both. Builds and starts nothing here.
#   ./scripts/release.ps1            rehearsal: everything except publishing
#   ./scripts/release.ps1 -Publish   also creates the GitHub release. The app offers it as an update from then on.
# The version is the top heading of CHANGELOG.md. Needs the GitHub CLI, and the update key in the file below.
param([switch] $Publish, [string] $KeyFile = "$HOME\.driveprep-windows\update.key")
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = 'Tls12'
Set-Location "$PSScriptRoot\.."
$repo = 'shakedex/DrivePrep-Windows'
function Stop-Release([string] $why) { throw "Stopped: $why" }

# What is released
git fetch -q --tags origin
if (git status --porcelain) { Stop-Release 'there are changes that are not committed' }
$commit = git rev-parse HEAD
$version = & scripts\version.ps1
if ($version -notmatch '^20\d\d\.([1-9]|1[0-2])\.(0|[1-9]\d*)$') { Stop-Release "not a YEAR.MONTH.N version: $version" }
$lines = Get-Content CHANGELOG.md -Encoding utf8
$headings = @(0..($lines.Count - 1) | Where-Object { $lines[$_] -match '^## ' })
$end = if ($headings.Count -gt 1) { $headings[1] - 1 } else { $lines.Count - 1 }
$notes = ($lines[($headings[0] + 1)..$end] -join "`n").Trim()
if (-not $notes) { Stop-Release "CHANGELOG.md says nothing about $version" }
if (git tag -l "v$version") { Stop-Release "v$version is already released" }
$newest = git tag -l 'v20*' | ForEach-Object { [version] $_.Substring(1) } | Sort-Object | Select-Object -Last 1
if ($newest -and $newest -gt [version] $version) { Stop-Release "$version is older than $newest" }
if ($Publish) {
    if ($lines[$headings[0]] -match 'Unreleased') { Stop-Release "name the version in CHANGELOG.md first: ## $version" }
    if ((git branch --show-current) -ne 'main' -or $commit -ne (git rev-parse origin/main)) { Stop-Release 'not on the main branch as it is on GitHub' }
    if ((gh repo view $repo --json visibility -q .visibility) -ne 'PUBLIC') { Stop-Release "$repo is private, so nobody could download the app or its updates" }
}
$run = gh run list -R $repo -w ci.yml -c $commit --json databaseId,conclusion | ConvertFrom-Json | Select-Object -First 1
if ($run.conclusion -ne 'success') { Stop-Release "CI is not green for $commit" }

# The installer, exactly as CI built and tested it
$out = "$PWD\dist\release"
if (Test-Path $out) { Remove-Item $out -Recurse }
New-Item -ItemType Directory $out | Out-Null
gh run download $run.databaseId -R $repo -n DrivePrep-installer -D $out
$installer = "$out\DrivePrep-$version.exe"
if (-not (Test-Path $installer)) { Stop-Release "CI built no DrivePrep-$version.exe" }
"* DrivePrep $version from $($commit.Substring(0, 7))"

# Its signature
Invoke-WebRequest 'https://api.nuget.org/v3-flatcontainer/winsparkle/0.9.4/winsparkle.0.9.4.nupkg' -OutFile "$out\winsparkle.zip" -UseBasicParsing
if ((Get-FileHash "$out\winsparkle.zip").Hash -ne '452F4076A41CEBC81540DFA34AF9A28D4718AC976612C1F41A0581DDCBDF9007') { Stop-Release 'this is not the WinSparkle it should be' }
Expand-Archive "$out\winsparkle.zip" "$out\winsparkle"
$tool = "$out\winsparkle\tools\winsparkle-tool.exe"
$public = ([xml] (Get-Content src\DrivePrep\DrivePrep.csproj -Raw)).Project.PropertyGroup.UpdateKey.'#text'
if (-not (Test-Path $KeyFile)) { Stop-Release "no update key at $KeyFile" }
$signature = (& $tool sign --private-key-file $KeyFile $installer | Out-String).Trim()
& $tool verify --public-key $public --signature $signature $installer
if ($LASTEXITCODE -ne 0) { Stop-Release "the app would refuse this installer: the key in $KeyFile is not the one in DrivePrep.csproj" }
'* Signed, and the key in the app accepts it'
$feed = "$out\appcast.xml"
& scripts\feed.ps1 -Version $version -Installer $installer -Url "https://github.com/$repo/releases/download/v$version/DrivePrep-$version.exe" -Signature $signature -Notes $notes -Out $feed
'* Update feed written'
if (-not $Publish) { "`nRehearsal done, nothing was published.`n$installer`n$((Get-FileHash $installer).Hash)"; exit }

# Created as a draft first, so a release is never visible without its files. Publishing it creates the tag.
[IO.File]::WriteAllText("$out\notes.md", $notes)
gh release create "v$version" -R $repo --draft --target $commit --title "DrivePrep $version" --notes-file "$out\notes.md" $installer $feed
if ($LASTEXITCODE -ne 0) { Stop-Release 'GitHub did not take the release' }
gh release edit "v$version" -R $repo --draft=false --latest
Invoke-WebRequest "https://github.com/$repo/releases/latest/download/appcast.xml" -OutFile "$out\online.xml" -UseBasicParsing
if ((Get-FileHash "$out\online.xml").Hash -ne (Get-FileHash $feed).Hash) { Stop-Release 'published, but the update feed is not the new one yet. Check it again in a minute' }
"* Published: https://github.com/$repo/releases/tag/v$version"
