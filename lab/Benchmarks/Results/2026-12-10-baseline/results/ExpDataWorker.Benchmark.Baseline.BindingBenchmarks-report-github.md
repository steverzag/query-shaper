```

BenchmarkDotNet v0.14.0, Windows 11 (10.0.26300.10248)
Unknown processor
.NET SDK 10.0.401
  [Host]     : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2
  DefaultJob : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2


```
| Method           | Mean     | Error     | StdDev    | Gen0   | Gen1   | Allocated |
|----------------- |---------:|----------:|----------:|-------:|-------:|----------:|
| BindSimpleQuery  | 1.755 μs | 0.0118 μs | 0.0110 μs | 0.1583 |      - |   1.95 KB |
| BindFullQuery    | 9.119 μs | 0.0708 μs | 0.0627 μs | 0.7095 | 0.0076 |    8.7 KB |
| BindGroupedTable | 2.988 μs | 0.0162 μs | 0.0136 μs | 0.2136 |      - |   2.63 KB |
| BindBlendTable   | 4.068 μs | 0.0312 μs | 0.0276 μs | 0.3433 | 0.0038 |   4.23 KB |
