# Embed the exact compressed model used by the Windows build. Java class-file
# constants have a 65535-byte limit, so emit chunks joined at runtime.
$ErrorActionPreference = 'Stop'
$inputFile = Join-Path (Split-Path -Parent $PSScriptRoot) '源码/NoticeWeights.cs'
$outputFile = Join-Path $PSScriptRoot 'src/com/deskcard/mobile/NoticeWeights.java'
$source = [IO.File]::ReadAllText($inputFile)
$parts = [regex]::Matches($source, '"([A-Za-z0-9+/=]+)"')
$encoded = ($parts | ForEach-Object { $_.Groups[1].Value }) -join ''
$bytes = [Convert]::FromBase64String($encoded)
if ($bytes.Length -lt 10 -or $bytes[0] -ne 31 -or $bytes[1] -ne 139) { throw "Invalid notice model" }
$rows = [Text.StringBuilder]::new()
[void]$rows.AppendLine('// Generated from NoticeWeights.cs by ExportNoticeWeights.ps1.')
[void]$rows.AppendLine('package com.deskcard.mobile;')
[void]$rows.AppendLine('final class NoticeWeights {')
[void]$rows.AppendLine('    static String encoded() {')
[void]$rows.AppendLine("        StringBuilder out = new StringBuilder($($encoded.Length));")
foreach ($part in [regex]::Matches($encoded, '.{1,8192}')) {
    [void]$rows.AppendLine('        out.append("' + $part.Value + '");')
}
[void]$rows.AppendLine('        return out.toString();')
[void]$rows.AppendLine('    }')
[void]$rows.AppendLine('}')
$body = $rows.ToString()
if (![IO.File]::Exists($outputFile) -or [IO.File]::ReadAllText($outputFile) -cne $body) {
    [IO.File]::WriteAllText($outputFile, $body, [Text.UTF8Encoding]::new($false))
}
