# The version from the top heading of CHANGELOG.md. For Unreleased: a preview version for the current month.
$heading = (Get-Content "$PSScriptRoot\..\CHANGELOG.md" -Encoding utf8 | Where-Object { $_ -match '^## ' } | Select-Object -First 1).Substring(3).Trim()
if ($heading -eq 'Unreleased') { "$(Get-Date -Format 'yyyy.M').0" } else { $heading }
