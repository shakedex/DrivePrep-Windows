# Writes the update feed for one installer. Used by the release script and by the test of the updater.
param([Parameter(Mandatory)] [string] $Version, [Parameter(Mandatory)] [string] $Installer, [Parameter(Mandatory)] [string] $Url,
    [string] $Signature, [string] $Notes = '', [Parameter(Mandatory)] [string] $Out)
$ErrorActionPreference = 'Stop'
$text = { param($words) [Security.SecurityElement]::Escape($words) }
# The changelog's own simple Markdown: lines, bullets, bold and code.
$inside = $false
$body = foreach ($line in ($Notes -split "`r?`n")) {
    $html = (& $text $line) -replace '\*\*(.+?)\*\*', '<b>$1</b>' -replace '`(.+?)`', '<code>$1</code>'
    if ($html -match '^\s*[-*] (.*)') { if (-not $inside) { '<ul>'; $inside = $true }; "<li>$($Matches[1])</li>"; continue }
    if ($inside) { '</ul>'; $inside = $false }
    if ($html -match '^#+ (.*)') { "<h3>$($Matches[1])</h3>" } elseif ($html.Trim()) { "<p>$html</p>" }
}
if ($inside) { $body = @($body) + '</ul>' }
$page = '<html><head><meta charset="utf-8"><style>body{font:14px Segoe UI;margin:12px}@media(prefers-color-scheme:dark){body{background:#202020;color:#fff}}</style></head><body>' + ($body -join '') + '</body></html>'
$signed = if ($Signature) { " sparkle:edSignature=""$(& $text $Signature)""" }
$feed = @"
<?xml version="1.0" encoding="utf-8"?>
<rss version="2.0" xmlns:sparkle="http://www.andymatuschak.org/xml-namespaces/sparkle">
  <channel>
    <title>DrivePrep</title>
    <item>
      <title>DrivePrep $Version</title>
      <pubDate>$([DateTimeOffset]::UtcNow.ToString('r', [cultureinfo]::InvariantCulture))</pubDate>
      <sparkle:version>$Version</sparkle:version>
      <sparkle:minimumSystemVersion>10.0.22000</sparkle:minimumSystemVersion>
      <description>$(& $text $page)</description>
      <enclosure url="$(& $text $Url)" length="$((Get-Item $Installer).Length)" type="application/octet-stream" sparkle:os="windows-x64" sparkle:installerArguments="/SILENT /SP- /update=1"$signed />
    </item>
  </channel>
</rss>
"@
[IO.File]::WriteAllText($Out, $feed)   # without a byte order mark
