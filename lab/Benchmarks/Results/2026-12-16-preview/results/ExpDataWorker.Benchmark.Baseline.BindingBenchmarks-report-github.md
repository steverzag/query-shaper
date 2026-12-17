```

BenchmarkDotNet v0.14.0, Windows 11 (10.0.26300.10251)
Unknown processor
.NET SDK 11.0.101
  [Host]     : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2
  DefaultJob : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2


```
| Method           | Mean       | Error    | StdDev    | Gen0   | Gen1   | Allocated |
|----------------- |-----------:|---------:|----------:|-------:|-------:|----------:|
| BindSimpleQuery  |   990.5 ns | 15.87 ns |  14.84 ns | 0.1144 |      - |   1.41 KB |
| BindFullQuery    | 4,814.7 ns | 81.80 ns |  72.51 ns | 0.4883 |      - |   6.04 KB |
| BindGroupedTable | 1,709.9 ns | 34.07 ns |  71.12 ns | 0.1659 |      - |   2.05 KB |
| BindBlendTable   | 2,561.4 ns | 50.23 ns | 110.25 ns | 0.3433 | 0.0038 |   4.23 KB |
