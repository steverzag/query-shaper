```

BenchmarkDotNet v0.14.0, Windows 11 (10.0.26300.10251)
Unknown processor
.NET SDK 11.0.101
  [Host]     : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2
  DefaultJob : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2


```
| Method          | Mean      | Error     | StdDev    | Gen0   | Gen1   | Allocated |
|---------------- |----------:|----------:|----------:|-------:|-------:|----------:|
| QuerySimple     |  2.733 μs | 0.0334 μs | 0.0296 μs | 0.3967 |      - |   4.94 KB |
| QueryFull       | 14.510 μs | 0.1789 μs | 0.1586 μs | 1.8921 |      - |  23.85 KB |
| TableGrouped    | 28.928 μs | 0.3919 μs | 0.3273 μs | 3.6621 | 0.1221 |  46.02 KB |
| TableComputed   | 17.131 μs | 0.1998 μs | 0.1869 μs | 2.8076 |      - |  34.58 KB |
| ValidateFull    | 15.106 μs | 0.3002 μs | 0.3574 μs | 1.9531 |      - |  24.04 KB |
| ValidateGrouped | 29.479 μs | 0.4613 μs | 0.4315 μs | 3.6621 | 0.1221 |  46.32 KB |
