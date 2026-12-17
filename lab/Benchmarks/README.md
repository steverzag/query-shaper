# Benchmarks

BenchmarkDotNet over the libraries' hot paths, CPU only (no database), with allocations measured. The `Baseline`
folder is the set taken before the prerelease sprint's builds (decision 127, ROADMAP theme 10); every later build is
compared against it.

| Class | What it measures |
|---|---|
| `SelectorBenchmarks` | Parsing a selector, and parsing plus building its expression, over 8 selectors from a plain member to a condition |
| `BindingBenchmarks` | Binding request JSON (`QueryRequest`, `TableRequest`) under ASP.NET's web defaults |
| `BuildingBenchmarks` | Building the query for a request without running it (`Query`, `QueryTable`) and validating it |
| `DescribeBenchmarks` | `DescribeFields`, `DescribeSources` and completion |
| `ExecutionBenchmarks` | Running requests end to end over in-memory rows (1,000 and 10,000): pages, grouped and computed tables, in-memory functions (`Previous` / `Next`), a row set and a blend |

The model (`Order`, `Customer`, `OrderLine`) and the requests are in `Baseline/BenchModel.cs`.

## Running

```
dotnet run -c Release -- --filter '*Baseline*' --exporters github json --artifacts Results/<date>-<label>
```

On the .NET 11 SDK, `dotnet run` can hang while BenchmarkDotNet builds. Build first and run the program itself:

```
dotnet build -c Release
DOTNET_CLI_USE_MSBUILD_SERVER=0 MSBUILDDISABLENODEREUSE=1 ./bin/Release/net10.0/Benchmarks.exe --filter '*Baseline*' --exporters json --artifacts Results/<date>-<label>
```

`--filter '*Selector*'` (or any class name) runs one class. A quick check that every benchmark still runs, after an
API change:

```
dotnet run -c Release -- --filter '*Baseline*' --job Dry --inProcess
```

## Results

`Results/<date>-<label>/results/*-report-github.md` holds the tables; compare a new run with
`Results/2026-12-10-baseline`. Numbers move between machines: compare runs from the same machine, and look at the
ratio and the allocations more than the absolute times.

When a build renames or removes the API a benchmark calls (sprint step 2), the benchmark changes with it, keeping
what it measures.
