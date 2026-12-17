```

BenchmarkDotNet v0.14.0, Windows 11 (10.0.26300.10251)
Unknown processor
.NET SDK 11.0.101
  [Host]     : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2
  DefaultJob : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2


```
| Method        | Selector             | Mean       | Error     | StdDev    | Gen0   | Gen1   | Allocated |
|-------------- |--------------------- |-----------:|----------:|----------:|-------:|-------:|----------:|
| **Parse**         | **(Tota(...) 1.21 [37]** | **4,171.2 ns** |  **81.19 ns** |  **67.79 ns** | **0.7935** | **0.0076** |    **9985 B** |
| ParseAndBuild | (Tota(...) 1.21 [37] | 7,659.5 ns | 150.36 ns | 267.26 ns | 1.3428 |      - |   17036 B |
| **Parse**         | **Customer.Country**     |   **304.2 ns** |   **5.91 ns** |   **6.07 ns** | **0.0548** |      **-** |     **688 B** |
| ParseAndBuild | Customer.Country     |   453.8 ns |   6.06 ns |   5.37 ns | 0.0720 |      - |     904 B |
| **Parse**         | **Lines.Quantity|Sum()** |   **829.0 ns** |  **12.22 ns** |  **10.83 ns** | **0.1898** |      **-** |    **2384 B** |
| ParseAndBuild | Lines.Quantity|Sum() | 1,946.4 ns |  20.61 ns |  18.27 ns | 0.2594 |      - |    3296 B |
| **Parse**         | **Lines(...))|Sku [36]** | **2,068.6 ns** |  **39.56 ns** |  **48.59 ns** | **0.4234** |      **-** |    **5344 B** |
| ParseAndBuild | Lines(...))|Sku [36] | 2,160.1 ns |  41.43 ns |  40.69 ns | 0.4349 |      - |    5472 B |
| **Parse**         | **Today(...)edAt) [27]** | **1,689.4 ns** |  **30.60 ns** |  **43.89 ns** | **0.3738** | **0.0019** |    **4704 B** |
| ParseAndBuild | Today(...)edAt) [27] | 1,663.8 ns |  30.49 ns |  28.52 ns | 0.3757 | 0.0019 |    4736 B |
| **Parse**         | **Total**                |   **211.9 ns** |   **1.81 ns** |   **1.70 ns** | **0.0477** |      **-** |     **600 B** |
| ParseAndBuild | Total                |   301.8 ns |   6.09 ns |   9.49 ns | 0.0553 |      - |     696 B |
| **Parse**         | **Total(...) null [57]** | **3,868.0 ns** |  **74.04 ns** |  **90.93 ns** | **0.8392** | **0.0076** |   **10585 B** |
| ParseAndBuild | Total(...) null [57] | 8,092.1 ns | 136.67 ns | 114.13 ns | 1.4648 |      - |   18531 B |
| **Parse**         | **Total|Round(2)**       | **1,401.4 ns** |  **12.95 ns** |  **11.48 ns** | **0.3090** | **0.0019** |    **3880 B** |
| ParseAndBuild | Total|Round(2)       | 1,594.0 ns |  33.27 ns |  94.38 ns | 0.3052 |      - |    3976 B |
