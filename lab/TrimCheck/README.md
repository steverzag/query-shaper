# TrimCheck

An app with the trim and AOT analyzers on (decision 128.2). `dotnet build lab/TrimCheck` must report IL2026 and IL3050
on each numbered line of `Program.cs` that calls an annotated entry point, and nothing on `Paginate`.

Known gap: the analyzer doesn't report the implicit `string` → selector conversions (lines 15–16), though they carry
the attributes. A selector does nothing until it's built, through `SelectorExpressions` or the shaper, which warn.

Not in `Steverzag.QueryShaper.sln`, so a solution build stays free of these warnings.
