```

BenchmarkDotNet v0.14.0, Windows 11 (10.0.26300.10251)
Unknown processor
.NET SDK 10.0.401
  [Host]     : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2
  DefaultJob : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2


```
| Method          | Mean      | Error     | StdDev    | Gen0   | Gen1   | Allocated |
|---------------- |----------:|----------:|----------:|-------:|-------:|----------:|
| QuerySimple     |  3.023 μs | 0.0597 μs | 0.1336 μs | 0.3662 |      - |   4.65 KB |
| QueryFull       | 16.501 μs | 0.2949 μs | 0.5086 μs | 1.8311 |      - |  23.61 KB |
| TableGrouped    | 32.540 μs | 0.5707 μs | 0.4765 μs | 3.6621 | 0.2441 |   45.5 KB |
| TableComputed   | 20.446 μs | 0.3610 μs | 0.3377 μs | 2.8076 |      - |   35.1 KB |
| ValidateFull    | 16.291 μs | 0.3249 μs | 0.6781 μs | 1.8311 |      - |  23.44 KB |
| ValidateGrouped | 33.878 μs | 0.6714 μs | 1.1401 μs | 3.6621 | 0.2441 |  46.07 KB |
