```

BenchmarkDotNet v0.14.0, Windows 11 (10.0.26300.10248)
Unknown processor
.NET SDK 10.0.401
  [Host]     : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2
  DefaultJob : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2


```
| Method           | Mean         | Error      | StdDev     | Gen0     | Gen1    | Allocated  |
|----------------- |-------------:|-----------:|-----------:|---------:|--------:|-----------:|
| DescribeFields   | 2,641.424 μs | 18.1142 μs | 16.9440 μs | 125.0000 | 44.9219 | 1532.79 KB |
| DescribeSources  | 2,639.127 μs | 38.5548 μs | 34.1778 μs | 125.0000 | 46.8750 | 1534.09 KB |
| CompleteMember   |    15.997 μs |  0.1295 μs |  0.1211 μs |   0.7324 |       - |     9.1 KB |
| CompleteFunction |    54.895 μs |  0.3274 μs |  0.2902 μs |   3.3569 |  0.0610 |    41.6 KB |
| CompleteAll      |     8.345 μs |  0.0827 μs |  0.0733 μs |   1.1368 |       - |   13.94 KB |
