```

BenchmarkDotNet v0.14.0, Windows 11 (10.0.26300.10248)
Unknown processor
.NET SDK 10.0.401
  [Host]     : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2
  DefaultJob : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2


```
| Method          | Mean      | Error     | StdDev    | Median    | Gen0   | Gen1   | Allocated |
|---------------- |----------:|----------:|----------:|----------:|-------:|-------:|----------:|
| QuerySimple     |  8.665 μs | 0.0386 μs | 0.0342 μs |  8.661 μs | 0.3815 |      - |    4.8 KB |
| QueryFull       | 46.745 μs | 0.8649 μs | 0.9254 μs | 46.961 μs | 2.1362 |      - |  26.56 KB |
| TableGrouped    | 74.357 μs | 0.2318 μs | 0.2055 μs | 74.343 μs | 3.5400 | 0.1221 |  44.58 KB |
| TableComputed   | 54.324 μs | 0.2218 μs | 0.1966 μs | 54.341 μs | 3.1738 |      - |  38.91 KB |
| ValidateFull    | 45.605 μs | 0.9030 μs | 1.8033 μs | 45.815 μs | 2.0752 |      - |  26.65 KB |
| ValidateGrouped | 76.125 μs | 1.4070 μs | 2.1059 μs | 74.999 μs | 3.5400 | 0.1221 |  44.63 KB |
