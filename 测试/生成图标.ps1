param(
    [string] $Inkscape = 'inkscape.com'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$assets = Join-Path $root '源码/图标'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('PinDo-Icons-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
Add-Type -AssemblyName System.Drawing

# Store the small frames as 32-bit DIBs for shell and tray compatibility.
# ICO requires bottom-up BGRA and a 1-bit AND mask aligned to 32-bit rows.
function ConvertTo-IconFrame([string] $File, [int] $Size) {
    if ($Size -ge 64) {return ,([IO.File]::ReadAllBytes($File))}
    $bmp = [Drawing.Bitmap]::new($File)
    $ms = [IO.MemoryStream]::new()
    $writer = [IO.BinaryWriter]::new($ms)
    try {
        if ($bmp.Width -ne $Size -or $bmp.Height -ne $Size) {throw 'Unexpected frame size'}
        $bmp.RotateFlip([Drawing.RotateFlipType]::RotateNoneFlipY)
        $data = $bmp.LockBits([Drawing.Rectangle]::new(0,0,$Size,$Size),
            [Drawing.Imaging.ImageLockMode]::ReadOnly, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
        try {
            $pixels = [byte[]]::new(4*$Size*$Size)
            [Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pixels, 0, $pixels.Length)
        } finally { $bmp.UnlockBits($data) }
        $stride = 4 * [int][Math]::Ceiling($Size / 32.0)
        $mask = [byte[]]::new($Size*$stride)
        for ($y=0; $y -lt $Size; ++$y) {
            for ($x=0; $x -lt $Size; ++$x) {
                if ($pixels[4*($y*$Size+$x)+3] -eq 0) {
                    $offset = $y*$stride + ($x -shr 3)
                    $mask[$offset] = $mask[$offset] -bor (128 -shr ($x % 8))
                }
            }
        }
        $writer.Write([int]40)
        $writer.Write($Size)
        $writer.Write([int]($Size*2))
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([int]0)
        $writer.Write([int]$pixels.Length)
        $writer.Write([byte[]]::new(16))
        $writer.Write($pixels)
        $writer.Write($mask)
        return ,$ms.ToArray()
    } finally {
        $bmp.Dispose()
        $writer.Dispose()
        $ms.Dispose()
    }
}

$small = @(16,20,24,28,32)
$large = @(36,40,44,48,56,60,64,72,80,96,128,256)
$frames = $small + $large
$stream = [IO.MemoryStream]::new()
$ico = [IO.BinaryWriter]::new($stream)
Push-Location -LiteralPath $tmp
try {
    foreach ($variant in 'PinDo','PinDo-small') {
        if ($variant -eq 'PinDo') { $sizes = $large } else { $sizes = $small }
        $actions = ($sizes | ForEach-Object {"export-width:$_;export-height:$_;export-filename:icon-$_.png;export-do"}) -join ';'
        & $Inkscape "--actions=$actions" (Join-Path $assets "$variant.svg")
        if ($LASTEXITCODE -ne 0) {throw 'SVG export failed'}
    }
    $ico.Write([uint16]0)
    $ico.Write([uint16]1)
    $ico.Write([uint16]$frames.Count)
    $pos = 6+16*$frames.Count
    $payload = @{}
    foreach ($size in $frames) {
        $frame = ConvertTo-IconFrame (Join-Path $tmp "icon-$size.png") $size
        $payload[$size] = $frame
        $ico.Write([byte]($size % 256))
        $ico.Write([byte]($size % 256))
        $ico.Write([uint16]0)
        $ico.Write([uint16]1)
        $ico.Write([uint16]32)
        $ico.Write([int]$frame.Length)
        $ico.Write([int]$pos)
        $pos += $frame.Length
    }
    foreach ($size in $frames) { $ico.Write($payload[$size]) }
    [IO.File]::WriteAllBytes((Join-Path $assets 'PinDo.ico'),$stream.ToArray())
    $boardDir = Join-Path $root '安卓/res/drawable-nodpi'
    New-Item -ItemType Directory -Path $boardDir -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $tmp 'icon-256.png') -Destination (Join-Path $boardDir 'pindo_board.png') -Force
} finally {
    Pop-Location
    $ico.Dispose()
    $stream.Dispose()
    foreach ($size in $frames) {
        $file = Join-Path $tmp "icon-$size.png"
        if (Test-Path -LiteralPath $file -PathType Leaf) {Remove-Item -LiteralPath $file}
    }
    [IO.Directory]::Delete($tmp, $false)
}
