param(
    [Parameter(Mandatory = $true)][string] $Date,
    [Parameter(Mandatory = $true)][AllowEmptyCollection()][object[]] $Changes
)
$ErrorActionPreference = 'Stop'
if ($Date -ne (Get-Date -Format 'yyyy-MM-dd')) { throw 'Only updates for today are accepted.' }
if ($Changes.Count -eq 0) { return 'UNCHANGED' }
$json = ConvertTo-Json -InputObject @{ Date = $Date; Changes = $Changes } -Depth 5 -Compress
$payload = [Text.Encoding]::UTF8.GetBytes($json)
if ($payload.Length -gt 65532) { throw 'Update too large.' }
$start = New-Object System.Diagnostics.ProcessStartInfo
$start.FileName = Join-Path $PSScriptRoot 'PinDo-Preview.exe'
$start.Arguments = '--daily'
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.RedirectStandardInput = $true
for ($attempt = 0; $attempt -lt 4; $attempt++) {
    $process = [Diagnostics.Process]::Start($start)
    try {
        $inputStream = $process.StandardInput.BaseStream
        $inputStream.Write($payload, 0, $payload.Length)
        $inputStream.Close()
        if (-not $process.WaitForExit(25000)) { throw 'Timeout. Verify the card before retrying.' }
        switch ($process.ExitCode) {
            0  { return 'UPDATED' }
            10 { return 'UNCHANGED' }
            11 { if ($attempt -lt 3) { Start-Sleep -Seconds 4 } }
            13 { return 'QUEUED' }
            default { throw 'Update rejected. Re-check the date, task IDs, categories, states and notes.' }
        }
    } finally {
        $process.Dispose()
    }
}
throw 'Card busy, unavailable or in conflict. No forced update. Verify the card before retrying.'
