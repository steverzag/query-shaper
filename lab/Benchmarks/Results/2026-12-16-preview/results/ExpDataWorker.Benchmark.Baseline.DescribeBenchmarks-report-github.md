```

BenchmarkDotNet v0.14.0, Windows 11 (10.0.26300.10251)
Unknown processor
.NET SDK 11.0.101
  [Host]     : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2
  DefaultJob : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2


```
| Method           | Mean       | Error     | StdDev    | Gen0    | Gen1    | Allocated  |
|----------------- |-----------:|----------:|----------:|--------:|--------:|-----------:|
| DescribeFields   | 707.357 μs | 8.4919 μs | 7.9433 μs | 94.7266 | 36.1328 | 1171.21 KB |
| DescribeSources  | 699.042 μs | 6.4307 μs | 5.7007 μs | 93.7500 | 33.2031 | 1171.83 KB |
| CompleteMember   |   8.504 μs | 0.1125 μs | 0.1053 μs |  0.6561 |       - |     8.2 KB |
| CompleteFunction |  18.833 μs | 0.3751 μs | 0.5258 μs |  2.3193 |  0.0305 |   28.43 KB |
| CompleteAll      |   4.648 μs | 0.0390 μs | 0.0346 μs |  1.1139 |       - |   13.65 KB |
