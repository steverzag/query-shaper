```

BenchmarkDotNet v0.14.0, Windows 11 (10.0.26300.10251)
Unknown processor
.NET SDK 10.0.401
  [Host]     : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2
  DefaultJob : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2


```
| Method           | Mean       | Error      | StdDev     | Median     | Gen0    | Gen1    | Allocated  |
|----------------- |-----------:|-----------:|-----------:|-----------:|--------:|--------:|-----------:|
| DescribeFields   | 835.062 μs | 16.2885 μs | 15.9975 μs | 830.415 μs | 94.7266 | 40.0391 | 1168.55 KB |
| DescribeSources  | 829.461 μs |  9.6691 μs |  8.5714 μs | 831.695 μs | 93.7500 | 39.0625 | 1168.91 KB |
| CompleteMember   |   9.984 μs |  0.1435 μs |  0.1120 μs |   9.971 μs |  0.6714 |       - |    8.27 KB |
| CompleteFunction |  43.951 μs |  3.1024 μs |  8.3343 μs |  40.117 μs |  2.3193 |  0.0305 |    28.5 KB |
| CompleteAll      |   8.299 μs |  0.1646 μs |  0.3051 μs |   8.344 μs |  1.0681 |       - |   13.41 KB |
