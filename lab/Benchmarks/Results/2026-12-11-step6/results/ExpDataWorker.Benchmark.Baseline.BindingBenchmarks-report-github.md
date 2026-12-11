```

BenchmarkDotNet v0.14.0, Windows 11 (10.0.26300.10251)
Unknown processor
.NET SDK 10.0.401
  [Host]     : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2
  DefaultJob : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2


```
| Method           | Mean     | Error     | StdDev    | Gen0   | Allocated |
|----------------- |---------:|----------:|----------:|-------:|----------:|
| BindSimpleQuery  | 1.800 μs | 0.0831 μs | 0.2317 μs | 0.1144 |   1.41 KB |
| BindFullQuery    | 7.748 μs | 0.1484 μs | 0.1588 μs | 0.4883 |   6.04 KB |
| BindGroupedTable | 2.808 μs | 0.0561 μs | 0.0805 μs | 0.1640 |   2.05 KB |
| BindBlendTable   | 4.449 μs | 0.0835 μs | 0.0857 μs | 0.3433 |   4.23 KB |
