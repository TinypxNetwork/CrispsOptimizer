# Rewrites raw Private Use Area characters (Segoe Fluent Icons glyphs) in C# sources as \uXXXX escapes,
# so icon literals stay visible and reviewable in any editor. Safe to run repeatedly.
# ASCII-only on purpose: Windows PowerShell 5.1 reads BOM-less scripts as ANSI.
param(
    [string]$Root = (Join-Path $PSScriptRoot '..\src')
)

$utf8 = New-Object System.Text.UTF8Encoding $false
$pattern = New-Object System.Text.RegularExpressions.Regex ('[' + [char]0xE000 + '-' + [char]0xF8FF + ']')
$total = 0
Get-ChildItem -LiteralPath ([IO.Path]::GetFullPath($Root)) -Recurse -Filter *.cs |
    Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' } |
    ForEach-Object {
        $text = [IO.File]::ReadAllText($_.FullName, [Text.Encoding]::UTF8)
        $count = $pattern.Matches($text).Count
        if ($count -gt 0) {
            $fixed = $pattern.Replace($text, { param($m) '\u{0:X4}' -f [int][char]$m.Value })
            [IO.File]::WriteAllText($_.FullName, $fixed, $utf8)
            '{0,-40} {1} glyph(s) escaped' -f $_.Name, $count
            $script:total += $count
        }
    }
"total: $total"
