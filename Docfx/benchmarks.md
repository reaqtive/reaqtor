# Benchmarks

The benchmarks measure the paths that run for each event, each subscription and each checkpoint. They use [BenchmarkDotNet](https://benchmarkdotnet.org/). Each `Perf.*` project is beside the library that it measures, and the comment at the start of each benchmark class says what question the class answers.

Run the commands on this page from the root of the repository. The `eng/Run-Benchmarks.ps1` script needs PowerShell 7 (`pwsh`).

## Check that the benchmarks work

```powershell
./eng/Run-Benchmarks.ps1 -Dry
```

This builds every `Perf.*` project and runs each benchmark once. It fails if a benchmark does not build, throws or fails validation. To check one project, add its name:

```powershell
./eng/Run-Benchmarks.ps1 -Dry -Project Perf.Reaqtive.Linq
```

**A dry run is not a measurement.** Each benchmark runs once, with cold code, so the times and the allocations that it prints mean nothing.

## Measure

Leave out `-Dry` to measure. A full run takes about 30 to 75 seconds for each case, so select the benchmarks that answer your question:

```powershell
./eng/Run-Benchmarks.ps1 -Project Perf.Reaqtive.Linq -Filter *SubjectFanOut*
```

Leave out `-Filter` to run a whole project, and `-Project` too to run everything, which takes several hours.

To use other BenchmarkDotNet options, run the project itself. A filter matches the full name of a benchmark, which `--list flat` shows:

```powershell
dotnet run -c Release --project Reaqtive/Core/Perf.Reaqtive.Linq -- --list flat
dotnet run -c Release --project Reaqtive/Core/Perf.Reaqtive.Linq -- --filter '*SubjectFanOut*' --job Short
```

`--job Short` gives a quick indication. Use the default job for any result that you act on. Use `-- --help` to list all the options.

The script and the project both write the results to `BenchmarkDotNet.Artifacts`, which git ignores. The script creates a new folder there for each run, with `-dry` at the end of the name for a dry run. **`dotnet run` replaces the reports of the benchmark classes that it runs again**, so copy any results that you want to keep, or choose another folder with `--artifacts`.

### Prepare the machine

Results are only as good as the machine is quiet:

- Close other programs, and do not build or run tests at the same time.
- Use mains power and a high-performance power plan.
- Do not use a virtual machine or a container if you can avoid it.
- Prefer a desktop or a server. A laptop that parks its cores, moves work between fast and slow cores, or slows down as it gets hot gives meaningless results. The differences that this causes can be larger than the one you want to measure.

To test a machine, run the same benchmark twice without changing anything. If the two results differ by more than the change you are looking for, do not use that machine.

## Read the results

- **Mean** is the average time for one operation. The comment in the class says what an operation is, for example one event.
- **Error** is half of the 99.9% confidence interval of the mean. If the intervals (mean ± error) of two benchmarks overlap, you have not shown a difference.
- **StdDev** is the spread of the measurements. If it is large compared with the mean, or BenchmarkDotNet warns about a multimodal distribution, the machine was not quiet. Run again.
- **Ratio** compares a benchmark with the baseline of its category. Ratios are more use than times, because they change less between machines.
- **Allocated** is the memory allocated for one operation. It hardly depends on the machine, so even a small change is real.

## Compare two commits

Compare on the same machine, in the same session. Do not compare with numbers from an earlier day, another machine or the pipeline.

1. Put the older commit in a second worktree:

   ```powershell
   git worktree add --detach ../reaqtor-before main
   ```

2. Run the same benchmarks in each, alternately, at least twice:

   ```powershell
   foreach ($run in 1..2) {
       foreach ($side in 'before', 'after') {
           $root = $side -eq 'before' ? '../reaqtor-before' : '.'
           & "$root/eng/Run-Benchmarks.ps1" -Project Perf.Reaqtive.Linq -Filter *SubjectFanOut* -Output "BenchmarkDotNet.Artifacts/$side-$run"
       }
   }
   ```

3. First compare the two runs of the same commit. The difference between them is noise.
4. Then compare the commits. A change is real only if it is larger than the noise, has the same direction in every pair of runs, and the confidence intervals do not overlap. Look at the ratios to the baseline, not only at the times.
5. Remove the worktree:

   ```powershell
   git worktree remove --force ../reaqtor-before
   ```

If the change adds or changes a benchmark, copy that benchmark to the older worktree, so that both run the same code.

## Compare .NET 10 and .NET 11

```powershell
./eng/Run-Benchmarks.ps1 -Project Perf.Reaqtive.Linq -Filter *SubjectFanOut* -Runtimes net10.0, net11.0
```

This runs both runtimes in one session and puts them in one table. You need the .NET 10 runtime and the .NET 11 SDK. The `Runtime` column says which is which.

The ratios are all relative to one row: the baseline method on the first runtime. To see what the runtime changes, compare the two rows of the same method.

## Record what you find

Do not commit tables of results. They go out of date, and nobody can compare them with another machine.

If a result explains a decision, write a short note in the comment at the start of the benchmark class: the date, the runtime, the conclusion, and ratios from within one run. `Nuqleon/Core/BCL/Perf.Nuqleon.Memory/MemoizationKeyBenchmarks.cs` is an example. Use the default job for new findings.

## Add a benchmark project

1. Create a folder and a project beside the library, with a name that starts with `Perf.`. The project file needs only the target framework and the project references:

   ```xml
   <Project Sdk="Microsoft.NET.Sdk">

     <PropertyGroup>
       <TargetFramework>net10.0</TargetFramework>
     </PropertyGroup>

     <ItemGroup>
       <ProjectReference Include="..\Reaqtive.Linq\Reaqtive.Linq.csproj" />
     </ItemGroup>

   </Project>
   ```

   `Directory.Build.props` adds BenchmarkDotNet, the shared configuration and the entry point, so do not add a `Main` method.

2. Add the project to `All.slnx` and to the solution of its area, in a `perf` folder.
3. Add a public class with benchmarks. In the comment at the start, say what question it answers, and what is warm and what is cold.
4. Run the project with `-Dry`. The script and the benchmark pipeline find it by its name.

Good benchmarks in this repository:

- return a result, and create their input in the setup;
- check in the setup that they do the work that they claim to do;
- measure cold and warm caches separately, and use only the parameter values that answer the question;
- dispose what they create. A `PhysicalScheduler` that is not disposed stops the process from ending.

## What the pipelines do

| | When | What it does |
| --- | --- | --- |
| Build, in `azure-pipelines.yml` | Every pull request | Builds the benchmark projects, but does not run them. |
| Allocation tests, in the normal test projects | Every pull request | Fail if a path that is known not to allocate starts to allocate. They use `AllocationAssert.DoesNotAllocate`. |
| Full results, in `azure-pipelines-benchmarks.yml` | Weekly, or when someone starts it | Runs the benchmarks on Windows and Linux, and publishes the Markdown and JSON results as artifacts. Fails if a benchmark does not work. Choose "Check only" to run each one once without measuring. |

The build does not show whether the benchmarks still work, so run the project with `-Dry` if you change a benchmark or the code that it uses.

**No pipeline checks speed.** Hosted agents are too noisy, so no check fails because something is slower, and nobody is told. If a change can affect a path that matters, compare the two commits yourself and put the result in the pull request.
