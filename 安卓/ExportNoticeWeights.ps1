# Embed the same models as the Windows build. Java class-file constants have
# a 65535-byte limit, so emit chunks joined at runtime.
$ErrorActionPreference = 'Stop'
$sourceDirectory = Join-Path (Split-Path -Parent $PSScriptRoot) '源码'

function Write-ModelSource([string] $ClassName, [string] $InputName, [string] $Encoded, [string[]] $Settings) {
    $outputFile = Join-Path $PSScriptRoot "src/com/deskcard/mobile/$ClassName.java"
    $rows = [Text.StringBuilder]::new()
    [void]$rows.AppendLine("// Generated from $InputName by ExportNoticeWeights.ps1.")
    [void]$rows.AppendLine('package com.deskcard.mobile;')
    [void]$rows.AppendLine("final class $ClassName {")
    foreach ($line in $Settings) { [void]$rows.AppendLine("    $line") }
    [void]$rows.AppendLine('    static String encoded() {')
    [void]$rows.AppendLine("        StringBuilder out = new StringBuilder($($Encoded.Length));")
    foreach ($part in [regex]::Matches($Encoded, '.{1,8192}')) {
        [void]$rows.AppendLine('        out.append("' + $part.Value + '");')
    }
    [void]$rows.AppendLine('        return out.toString();')
    [void]$rows.AppendLine('    }')
    [void]$rows.AppendLine('}')
    $body = $rows.ToString()
    if (![IO.File]::Exists($outputFile) -or [IO.File]::ReadAllText($outputFile) -cne $body) {
        [IO.File]::WriteAllText($outputFile, $body, [Text.UTF8Encoding]::new($false))
    }
}

$notice = [IO.File]::ReadAllText((Join-Path $sourceDirectory 'NoticeWeights.cs'))
$parts = [regex]::Matches($notice, '"([A-Za-z0-9+/=]+)"')
$encoded = ($parts | ForEach-Object { $_.Groups[1].Value }) -join ''
$bytes = [Convert]::FromBase64String($encoded)
if ($bytes.Length -lt 10 -or $bytes[0] -ne 31 -or $bytes[1] -ne 139) { throw "Invalid notice model" }
Write-ModelSource 'NoticeWeights' 'NoticeWeights.cs' $encoded

$category = [IO.File]::ReadAllText((Join-Path $sourceDirectory 'TaskCategoryModel.cs'))
$data = [regex]::Match($category, 'const string Data\s*=\s*@"([A-Za-z0-9+/=\s]+)"')
$encoded = $data.Groups[1].Value -replace '\s', ''
if ([Convert]::FromBase64String($encoded).Length -lt 8) { throw "Invalid category model" }
# Keep the Java decision boundary in sync when the Python trainer changes scale or cutoff.
$labels = [regex]::Match($category, 'Labels\s*=\s*\{\s*("[a-z]+"\s*,\s*"[a-z]+"\s*,\s*"[a-z]+")\s*\}').Groups[1].Value
$scale = [regex]::Match($category, 'scores\[best\]\)\s*/\s*([0-9.]+)\)').Groups[1].Value
$cutoff = [regex]::Match($category, '1\.0\s*/\s*sum\s*>=\s*([0-9.]+)\s*\?').Groups[1].Value
if (!$labels -or !$scale -or !$cutoff) { throw "Invalid category model settings" }
Write-ModelSource 'TaskCategoryWeights' 'TaskCategoryModel.cs' $encoded @(
    "static final String[] LABELS = { $labels };"
    "static final double SCALE = $scale;"
    "static final double CUTOFF = $cutoff;"
)
