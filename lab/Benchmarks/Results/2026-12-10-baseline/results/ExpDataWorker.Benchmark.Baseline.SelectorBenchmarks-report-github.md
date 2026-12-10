```

BenchmarkDotNet v0.14.0, Windows 11 (10.0.26300.10248)
Unknown processor
.NET SDK 10.0.401
  [Host]     : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2
  DefaultJob : .NET 10.0.16 (10.0.1626.57010), X64 RyuJIT AVX2


```
| Method        | Selector             | Mean        | Error     | StdDev    | Gen0   | Gen1   | Allocated |
|-------------- |--------------------- |------------:|----------:|----------:|-------:|-------:|----------:|
| **Parse**         | **(Tota(...) 1.21 [37]** |  **6,632.1 ns** |  **21.16 ns** |  **18.76 ns** | **0.5951** |      **-** |    **7534 B** |
| ParseAndBuild | (Tota(...) 1.21 [37] | 20,501.2 ns |  95.35 ns |  79.62 ns | 1.6479 |      - |   21214 B |
| **Parse**         | **Customer.Country**     |    **663.5 ns** |   **4.27 ns** |   **4.00 ns** | **0.0801** |      **-** |    **1008 B** |
| ParseAndBuild | Customer.Country     |  1,035.0 ns |   6.78 ns |   6.01 ns | 0.1240 |      - |    1560 B |
| **Parse**         | **Lines.Quantity|Sum()** |  **2,324.4 ns** |  **13.52 ns** |  **12.65 ns** | **0.1984** |      **-** |    **2505 B** |
| ParseAndBuild | Lines.Quantity|Sum() |  5,918.3 ns |  22.10 ns |  20.67 ns | 0.2975 |      - |    3752 B |
| **Parse**         | **Lines(...))|Sku [36]** |  **4,231.7 ns** |  **20.77 ns** |  **19.43 ns** | **0.4158** | **0.0019** |    **5232 B** |
| ParseAndBuild | Lines(...))|Sku [36] |  4,867.9 ns |  29.21 ns |  27.32 ns | 0.4425 |      - |    5568 B |
| **Parse**         | **Today(...)edAt) [27]** |  **2,588.2 ns** |  **73.05 ns** | **204.83 ns** | **0.3357** |      **-** |    **4355 B** |
| ParseAndBuild | Today(...)edAt) [27] |  2,871.4 ns |  39.90 ns |  35.37 ns | 0.3357 |      - |    4387 B |
| **Parse**         | **Total**                |    **464.9 ns** |   **4.46 ns** |   **4.17 ns** | **0.0629** |      **-** |     **793 B** |
| ParseAndBuild | Total                |    677.5 ns |   5.44 ns |   4.25 ns | 0.0873 |      - |    1096 B |
| **Parse**         | **Total(...) null [57]** |  **5,802.3 ns** |  **51.20 ns** |  **45.38 ns** | **0.7553** | **0.0038** |    **9505 B** |
| ParseAndBuild | Total(...) null [57] | 19,169.7 ns | 188.80 ns | 176.60 ns | 1.4038 |      - |   17842 B |
| **Parse**         | **Total|Round(2)**       |  **2,669.0 ns** |  **19.32 ns** |  **18.07 ns** | **0.2995** | **0.0019** |    **3779 B** |
| ParseAndBuild | Total|Round(2)       |  1,568.4 ns |  23.67 ns |  55.79 ns | 0.3242 |      - |    4080 B |
