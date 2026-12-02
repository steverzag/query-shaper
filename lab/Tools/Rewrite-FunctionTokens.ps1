#requires -Version 7
<#
.SYNOPSIS
    One-off migration of grammar 0.3 function tokens ($FN_*) to grammar 0.4 names (decision 077).

.DESCRIPTION
    Dry run by default: prints what would change and every place that needs a person. -Apply writes the files.
    Not shipped; delete once the migration is done.

    Rules:
    - $FN_<TOKEN> becomes its name from decision 077's table; tokens without an entry get a generated name
      (family prefix dropped, PascalCase) and are listed for review.
    - "()" is added where the token has no "(" after it. A space before "(" is kept, so the "no space before '('"
      tests keep testing that.
    - A string literal that is exactly a token ("$FN_X") in .cs/.ts/.js is usually a registration or a lookup, so
      it becomes the bare name, without "()", and is listed for review.
    - STR_LENGTH is removed: "X|$FN_STR_LENGTH" becomes "X|Length", and "$FN_STR_LENGTH(arg)" becomes "arg|Length".
    - Left as is, and listed: lower-case tokens (case-sensitivity tests), prose and wildcards ("$FN_AGGR_*",
      "$FN_<VENDOR>_"), and tokens that aren't functions.
    - SelectorDefaults function constants in .cs outside src/ hold names in 0.4, so where they're concatenated into
      selector text they get "()": SelectorDefaults.X + "|Number" -> SelectorDefaults.X + "()|Number",
      "Items|" + SelectorDefaults.X -> "Items|" + SelectorDefaults.X + "()", and {SelectorDefaults.X} in an
      interpolated string -> {SelectorDefaults.X}(). A constant used alone (a token, a lookup) is left as is.
      Constants removed in 0.4 (StringLength, FunctionStart, ComplexSelectorStart) are listed.
    - In Markdown, a backticked family name with a table entry (`DT_DIFFDAYS`) becomes its name (`DiffDays`);
      the rest (`DT_ADD*`, `ADDYEARS`) is listed.

.EXAMPLE
    pwsh lab/Tools/Rewrite-FunctionTokens.ps1
    pwsh lab/Tools/Rewrite-FunctionTokens.ps1 -Apply -ReportPath artifacts/rewrite-report.md
    pwsh lab/Tools/Rewrite-FunctionTokens.ps1 -Root ../ShapelyShop -Path . -Exclude 'ShapelyShop.UI/src/grid/friendlySelectors.ts'
#>
[CmdletBinding()]
param(
    [string] $Root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path,
    [string[]] $Path = @('src', 'tests', 'samples', 'lab', 'docs', 'README.md'),
    [string[]] $Exclude = @('docs/decisions.md', 'docs/ROADMAP.md', '**/CHANGELOG.md', 'lab/Tools/**'),
    [string] $ReportPath,
    [switch] $Apply
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# pwsh -File passes "a,b" as one string.
$Path = @($Path | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
$Exclude = @($Exclude | ForEach-Object { $_ -split ',' } | Where-Object { $_ })

$names = [System.Collections.Generic.Dictionary[string, string]]::new([StringComparer]::Ordinal)
@{
    AGGR_COUNT = 'Count'; AGGR_LONG_COUNT = 'LongCount'; AGGR_COUNTDISTINCT = 'CountDistinct'; AGGR_SUM = 'Sum'
    AGGR_AVG = 'Average'; AGGR_MIN = 'Min'; AGGR_MAX = 'Max'
    ELM_FIRST = 'First'; ELM_LAST = 'Last'; ELM_ATINDEX = 'ElementAt'
    ORDER_ASC = 'OrderBy'; ORDER_DESC = 'OrderByDescending'; THEN_ORDER_ASC = 'ThenBy'; THEN_ORDER_DESC = 'ThenByDescending'
    MATH_CEILING = 'Ceiling'; MATH_FLOOR = 'Floor'; MATH_ROUND = 'Round'; MATH_TRUNCATE = 'Truncate'; MATH_SIGN = 'Sign'
    MATH_POW = 'Pow'; MATH_SQRT = 'Sqrt'; MATH_EXP = 'Exp'; MATH_LOG = 'Log'; MATH_LOG10 = 'Log10'
    MATH_SIN = 'Sin'; MATH_COS = 'Cos'; MATH_TAN = 'Tan'; MATH_ASIN = 'Asin'; MATH_ACOS = 'Acos'; MATH_ATAN = 'Atan'
    MATH_ATAN2 = 'Atan2'; MATH_MAX = 'Greatest'; MATH_MIN = 'Least'
    STR_TOUPPER = 'ToUpper'; STR_TOLOWER = 'ToLower'; STR_TRIM = 'Trim'; STR_TRIMSTART = 'TrimStart'; STR_TRIMEND = 'TrimEnd'
    STR_SUBSTRING = 'Substring'; STR_INDEXOF = 'IndexOf'; STR_REPLACE = 'Replace'; STR_CONTAINS = 'Contains'
    STR_STARTSWITH = 'StartsWith'; STR_ENDSWITH = 'EndsWith'; STR_CONCAT = 'Concat'; STR_JOIN = 'Join'
    STR_COMPARE = 'Compare'; STR_ISNULLOREMPTY = 'IsNullOrEmpty'; STR_ISNULLORWHITESPACE = 'IsNullOrWhiteSpace'
    DT_ADDYEARS = 'AddYears'; DT_ADDMONTHS = 'AddMonths'; DT_ADDDAYS = 'AddDays'; DT_ADDHOURS = 'AddHours'
    DT_ADDMINUTES = 'AddMinutes'; DT_ADDSECONDS = 'AddSeconds'; DT_ADDMILLISECONDS = 'AddMilliseconds'
    DT_NOW = 'Now'; DT_UTCNOW = 'UtcNow'; DT_NOWOFFSET = 'NowOffset'; DT_UTCNOWOFFSET = 'UtcNowOffset'; DT_TODAY = 'Today'
    DT_DATETIME = 'DateTime'; DT_DATEONLY = 'DateOnly'; DT_TIMEONLY = 'TimeOnly'
    DT_DIFFDAYS = 'DiffDays'; DT_DIFFHOURS = 'DiffHours'; DT_DIFFMINUTES = 'DiffMinutes'; DT_DIFFSECONDS = 'DiffSeconds'
    DT_DIFFWEEKS = 'DiffWeeks'; DT_DIFFMONTHS = 'DiffMonths'; DT_DIFFYEARS = 'DiffYears'
    COALESCE = 'Coalesce'

    # Test and example functions in this repository.
    TESTPIPE_SUM = 'TestPipeSum'; TESTSIG_PICK = 'TestSigPick'; TESTSIG_AMBIG = 'TestSigAmbig'
    TESTSIG_UNSIGNED = 'TestSigUnsigned'; TESTTABLE_PERCENT = 'TestTablePercent'; TESTTABLE_COPIED = 'TestTableCopied'
    TESTTABLE_ANSWER = 'TestTableAnswer'; TESTTABLE_EMPTY = 'TestTableEmpty'; TESTNULL_ORZERO = 'TestNullOrZero'
    TESTNULL_DOUBLED = 'TestNullDoubled'; ACME_PERCENT = 'Percent'; ACME_CLAMP = 'Clamp'; ACME_DISTANCE = 'Distance'
    NOPE = 'Nope'; X = 'X'; F = 'F'
}.GetEnumerator() | ForEach-Object { $names[$_.Key] = $_.Value }

$families = @('THEN_ORDER', 'AGGR', 'ELM', 'ORDER', 'MATH', 'STR', 'DT')
$notFunctions = @('ARITH_OPERATION')
$extensions = @('.cs', '.md', '.http', '.json', '.ts', '.tsx', '.js', '.csproj', '.props', '.razor', '.cshtml', '.txt')
$codeExtensions = @('.cs', '.ts', '.tsx', '.js')
$ignoredDirectories = @('bin', 'obj', 'node_modules', '.git', 'dist', 'artifacts')

$tokenRegex = [regex]'(?<![A-Za-z0-9_$])\$FN_(?<body>[A-Za-z0-9]+(?:_[A-Za-z0-9]+)*)'
$familyProseRegex = [regex]'(?<![\w$])(?:THEN_ORDER|AGGR|ELM|ORDER|MATH|STR|DT)_[A-Z0-9_]*[A-Z0-9*]'
$backtickedFamilyRegex = [regex]'`(?<key>(?:(?:THEN_ORDER|AGGR|ELM|ORDER|MATH|STR|DT)_[A-Z0-9_]*[A-Z0-9])|COALESCE)`'

$nonFunctionConstants = @('PropertyDelimiter', 'ComplexSelectorStart', 'FunctionStart', 'ArithmeticOperation')
$removedConstants = @('StringLength', 'FunctionStart', 'ComplexSelectorStart')
$defaultsInterpolationRegex = [regex]'\{SelectorDefaults\.(?<name>\w+)\}(?!\()'
$defaultsBeforeStringRegex = [regex]'SelectorDefaults\.(?<name>\w+)(?<plus>\s*\+\s*)(?<quote>\$@"|@\$"|\$"|@"|")(?!\(|"")'
$defaultsAfterStringRegex = [regex]'(?<pre>"\s*\+\s*)SelectorDefaults\.(?<name>\w+)(?!\w|\s*\+|\})'
$defaultsAnyRegex = [regex]'(?<!nameof\()SelectorDefaults\.(?<name>\w+)'
$defaultsAliasRegex = [regex]'(?<alias>\w+)\s*=\s*SelectorDefaults\.(?<name>\w+)\s*;'

$script:review = [System.Collections.Generic.List[object]]::new()
$script:counts = [System.Collections.Generic.Dictionary[string, int]]::new([StringComparer]::Ordinal)
$script:generated = [System.Collections.Generic.Dictionary[string, string]]::new([StringComparer]::Ordinal)
$script:file = $null
$script:text = $null
$script:isCode = $false

function ConvertTo-GlobRegex([string] $glob) {
    $pattern = [regex]::Escape($glob.Replace('\', '/')) -replace '\\\*\\\*/', '(.*/)?' -replace '\\\*\\\*', '.*' -replace '\\\*', '[^/]*'
    [regex]"^$pattern$"
}

function Get-LineNumber([int] $index) {
    $line = 1
    for ($i = 0; $i -lt $index -and $i -lt $script:text.Length; $i++) {
        if ($script:text[$i] -eq "`n") { $line++ }
    }
    $line
}

function Get-LineText([int] $index) {
    $start = $script:text.LastIndexOf("`n", [Math]::Max(0, [Math]::Min($index, $script:text.Length - 1))) + 1
    $end = $script:text.IndexOf("`n", $start)
    if ($end -lt 0) { $end = $script:text.Length }
    $script:text.Substring($start, $end - $start).Trim()
}

function Add-Review([string] $kind, [int] $index, [string] $detail = '') {
    $script:review.Add([pscustomobject]@{
            Kind   = $kind
            File   = $script:file
            Line   = Get-LineNumber $index
            Detail = $detail
            Text   = Get-LineText $index
        })
}

function Get-Name([string] $body, [int] $index) {
    if ($names.ContainsKey($body)) { return $names[$body] }

    $rest = $body
    foreach ($family in $families) {
        if ($rest.StartsWith("${family}_", [StringComparison]::Ordinal)) { $rest = $rest.Substring($family.Length + 1); break }
    }
    $name = -join ($rest.Split('_') | ForEach-Object { $_.Substring(0, 1).ToUpperInvariant() + $_.Substring(1).ToLowerInvariant() })
    if (-not $script:generated.ContainsKey($body)) {
        $script:generated[$body] = $name
        Add-Review 'No table entry: generated name' $index "`$FN_$body -> $name"
    }
    $name
}

function Find-Close([string] $text, [int] $open) {
    $depth = 0
    $quoted = $false
    for ($i = $open; $i -lt $text.Length; $i++) {
        $c = $text[$i]
        if ($c -eq "`n") { return -1 }
        if ($c -eq '"') { $quoted = -not $quoted; continue }
        if ($quoted) { continue }
        if ($c -eq '(') { $depth++ }
        elseif ($c -eq ')') { $depth--; if ($depth -eq 0) { return $i } }
    }
    -1
}

function Get-LastSolid([System.Text.StringBuilder] $sb) {
    for ($i = $sb.Length - 1; $i -ge 0; $i--) {
        if (-not [char]::IsWhiteSpace($sb[$i])) { return $sb[$i] }
    }
    [char]0
}

function Add-Count([string] $key) {
    $script:counts[$key] = 1 + ($script:counts.ContainsKey($key) ? $script:counts[$key] : 0)
}

function Convert-Text([string] $text, [int] $offset) {
    $sb = [System.Text.StringBuilder]::new()
    $pos = 0
    while ($true) {
        $m = $tokenRegex.Match($text, $pos)
        if (-not $m.Success) { break }

        $start = $m.Index
        $end = $m.Index + $m.Length
        $at = $offset + $start
        $body = $m.Groups['body'].Value
        $original = $m.Value
        $next = $end -lt $text.Length ? $text[$end] : [char]0
        $prev = $start -gt 0 ? $text[$start - 1] : [char]0
        [void]$sb.Append($text, $pos, $start - $pos)
        $pos = $end

        if ((Get-LineText $at) -match 'old syntax') {
            Add-Review 'On an "old syntax" line (migration hint): left as is' $at $original
            [void]$sb.Append($original); continue
        }
        if ($next -in [char]'_', [char]'*', [char]'…') {
            Add-Review 'Prose or wildcard: left as is' $at $original
            [void]$sb.Append($original); continue
        }
        if ($body -cmatch '[a-z]') {
            Add-Review 'Not upper case (a case-sensitivity test?): left as is' $at $original
            [void]$sb.Append($original); continue
        }
        if ($body -in $notFunctions) {
            Add-Review 'Not a function: left as is' $at $original
            [void]$sb.Append($original); continue
        }

        $bare = $script:isCode -and (($prev -eq [char]'"' -and $next -eq [char]'"') -or ($prev -eq [char]"'" -and $next -eq [char]"'"))

        if ($body -ceq 'STR_LENGTH') {
            if ($bare) {
                Add-Review 'STR_LENGTH as a bare string: left as is (the function is removed)' $at $original
                [void]$sb.Append($original); continue
            }
            $consumed = $end
            if ($next -eq [char]'(') {
                $close = Find-Close $text $end
                if ($close -lt 0) {
                    Add-Review 'STR_LENGTH: no closing ")" on the line, left as is' $at $original
                    [void]$sb.Append($original); continue
                }
                $inner = $text.Substring($end + 1, $close - $end - 1)
                if ($inner.Trim().Length -gt 0) {
                    $argument = (Convert-Text $inner ($offset + $end + 1)).Trim()
                    [void]$sb.Append("$argument|Length")
                    $pos = $close + 1
                    Add-Count 'STR_LENGTH (static)'
                    Add-Review 'STR_LENGTH(arg) rewritten as arg|Length: check it' $at
                    continue
                }
                $consumed = $close + 1
            }
            if ((Get-LastSolid $sb) -eq [char]'|') {
                [void]$sb.Append('Length')
                $pos = $consumed
                Add-Count 'STR_LENGTH (piped)'
                continue
            }
            Add-Review 'STR_LENGTH with no piped value: left as is' $at $original
            [void]$sb.Append($original); continue
        }

        $name = Get-Name $body $at
        Add-Count $body

        if ($bare) {
            [void]$sb.Append($name)
            Add-Review 'Bare token in a string: written without "()" (a selector needs them)' $at "$original -> $name"
            continue
        }
        if ($next -eq [char]'(') { [void]$sb.Append($name); continue }

        $j = $end
        while ($j -lt $text.Length -and ($text[$j] -eq [char]' ' -or $text[$j] -eq [char]"`t")) { $j++ }
        if ($j -gt $end -and $j -lt $text.Length -and $text[$j] -eq [char]'(') { [void]$sb.Append($name); continue }

        [void]$sb.Append("$name()")
    }
    [void]$sb.Append($text, $pos, $text.Length - $pos)
    $sb.ToString()
}

function Convert-Defaults([string] $text) {
    foreach ($m in $defaultsAnyRegex.Matches($text)) {
        if ($m.Groups['name'].Value -in $removedConstants) {
            Add-Review 'SelectorDefaults constant removed in 0.4: rewrite by hand' $m.Index $m.Value
        }
    }
    $isFunction = { param($name) $name -notin $nonFunctionConstants -and $name -notin $removedConstants }
    foreach ($m in $defaultsAliasRegex.Matches($text)) {
        if (& $isFunction $m.Groups['name'].Value) {
            Add-Review 'Alias of a SelectorDefaults function: its uses are not rewritten, check them' $m.Index "$($m.Groups['alias'].Value) = SelectorDefaults.$($m.Groups['name'].Value)"
        }
    }

    $text = $defaultsInterpolationRegex.Replace($text, {
            param($m)
            if (-not (& $isFunction $m.Groups['name'].Value)) { return $m.Value }
            Add-Count 'SelectorDefaults: () added'
            Add-Review 'SelectorDefaults in an interpolated string: () added (check it is a selector, not a message)' $m.Index $m.Value
            "$($m.Value)()"
        })
    $text = $defaultsBeforeStringRegex.Replace($text, {
            param($m)
            if (-not (& $isFunction $m.Groups['name'].Value)) { return $m.Value }
            Add-Count 'SelectorDefaults: () added'
            $after = $m.Index + $m.Length -lt $text.Length ? $text[$m.Index + $m.Length] : [char]0
            if ($after -notin [char]'|', [char]'"') {
                Add-Review 'SelectorDefaults + "text": () added (check it is a selector, not a message)' $m.Index $m.Value
            }
            "SelectorDefaults.$($m.Groups['name'].Value)$($m.Groups['plus'].Value)$($m.Groups['quote'].Value)()"
        })
    $text = $defaultsAfterStringRegex.Replace($text, {
            param($m)
            if (-not (& $isFunction $m.Groups['name'].Value)) { return $m.Value }
            Add-Count 'SelectorDefaults: () added'
            "$($m.Value) + `"()`""
        })
    $text
}

function Convert-MarkdownFamilies([string] $text) {
    $text = $backtickedFamilyRegex.Replace($text, {
            param($m)
            $key = $m.Groups['key'].Value
            if (-not $names.ContainsKey($key)) { return $m.Value }
            Add-Count "``$key`` (Markdown)"
            "``$($names[$key])``"
        })
    foreach ($m in $familyProseRegex.Matches($text)) {
        Add-Review 'Family name without $FN_ in Markdown: rewrite by hand' $m.Index $m.Value
    }
    $text
}

$excludeRegexes = $Exclude | ForEach-Object { ConvertTo-GlobRegex $_ }
$rootFull = (Resolve-Path $Root).Path

$files = foreach ($entry in $Path) {
    $full = Join-Path $rootFull $entry
    if (Test-Path $full -PathType Leaf) { Get-Item $full }
    elseif (Test-Path $full -PathType Container) { Get-ChildItem $full -Recurse -File }
}
$files = $files | Where-Object {
    $relative = [IO.Path]::GetRelativePath($rootFull, $_.FullName).Replace('\', '/')
    $segments = $relative.Split('/')
    ($_.Extension -in $extensions) -and
    -not ($segments | Where-Object { $_ -in $ignoredDirectories }) -and
    -not ($excludeRegexes | Where-Object { $_.IsMatch($relative) })
} | Sort-Object FullName -Unique

$changed = 0
foreach ($item in $files) {
    $script:file = [IO.Path]::GetRelativePath($rootFull, $item.FullName).Replace('\', '/')
    $bytes = [IO.File]::ReadAllBytes($item.FullName)
    $hasBom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
    $script:text = [IO.File]::ReadAllText($item.FullName)
    $script:isCode = $item.Extension -in $codeExtensions

    $original = $script:text
    $converted = $tokenRegex.IsMatch($original) ? (Convert-Text $original 0) : $original

    # Review positions below refer to the token-converted text.
    $script:text = $converted
    if ($item.Extension -eq '.cs' -and -not $script:file.StartsWith('src/')) {
        $converted = Convert-Defaults $converted
    }
    if ($item.Extension -eq '.md') {
        $converted = Convert-MarkdownFamilies $converted
    }
    if ($converted -ceq $original) { continue }

    $changed++
    if ($Apply) {
        [IO.File]::WriteAllText($item.FullName, $converted, [Text.UTF8Encoding]::new($hasBom))
    }
}

$mode = $Apply ? 'Applied' : 'Dry run (pass -Apply to write)'
$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add("# Function token rewrite: $mode")
$lines.Add('')
$lines.Add("Root: $rootFull. Files scanned: $(@($files).Count). Files changed: $changed. Tokens rewritten: $(($script:counts.Values | Measure-Object -Sum).Sum).")
$lines.Add('')
$lines.Add('## Rewritten')
$lines.Add('')
foreach ($pair in $script:counts.GetEnumerator() | Sort-Object Value -Descending) {
    $target = $pair.Key.StartsWith('STR_LENGTH') ? 'Length' :
        $names.ContainsKey($pair.Key) ? $names[$pair.Key] :
        $script:generated.ContainsKey($pair.Key) ? $script:generated[$pair.Key] : ''
    $lines.Add("- $($pair.Key)$($target ? " -> $target" : '') : $($pair.Value)")
}
foreach ($group in $script:review | Group-Object Kind | Sort-Object Name) {
    $lines.Add('')
    $lines.Add("## $($group.Name) ($($group.Count))")
    $lines.Add('')
    foreach ($r in $group.Group | Sort-Object File, Line) {
        $detail = $r.Detail ? " [$($r.Detail)]" : ''
        $lines.Add("- $($r.File):$($r.Line)$detail  $($r.Text)")
    }
}

if ($ReportPath) {
    $reportFull = [IO.Path]::IsPathRooted($ReportPath) ? $ReportPath : (Join-Path $rootFull $ReportPath)
    New-Item -ItemType Directory -Force (Split-Path $reportFull) | Out-Null
    [IO.File]::WriteAllLines($reportFull, $lines)
    Write-Host "$mode. Files changed: $changed. Report: $reportFull"
}
else {
    $lines | ForEach-Object { Write-Host $_ }
}
