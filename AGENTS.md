# Repository Guidance for Agents and Contributors

## Building and Testing
- Solution: `IndustrialPark.sln` (targets `net10.0-windows`).
- CI (`.github/workflows/build.yml`) runs on `windows-2022` with `dotnet build IndustrialPark.sln --configuration Release --no-restore -m:1` and executes `IndustrialParkTest.exe` (xUnit v3, parallel by default across test classes).
- Git submodules (`HipHopTool`, `RenderWareFile`) are required for building (`git submodule update --init --recursive`).

## `IndustrialParkTest` Organization and Naming
- Place every test and test-helper `.cs` file inside its matching domain subfolder under `IndustrialParkTest/`: `Rendering/`, `Gizmos/`, `MainWindow/`, `ArchiveEditors/`, `AssetEditors/`, `Archives/`, `Assets/`, `Audio/`, `SaveFiles/`, `Randomizer/`, `Undo/`, `Scripting/`, `Hans/`, `Updater/`, `Infrastructure/`, or `TestInfrastructure/`.
- Keep only `GlobalUsings.cs` at the `IndustrialParkTest/` root and `Properties/AssemblyInfo.cs` in `Properties/`.
- Declare a matching child namespace (`namespace IndustrialParkTest.<Folder>;`) in every file inside a domain subfolder. This is enforced by `.editorconfig` (`IDE0130`) and `TestInfrastructure/TestSuiteLayoutGuardTests.cs`.
- Shared test fixtures and assertion helpers live in `TestInfrastructure/` (`IndustrialParkTest.TestInfrastructure`) and are globally imported via `IndustrialParkTest/GlobalUsings.cs`.
- Name test files and classes after the domain behavior under test; avoid historical pass names (`Wave*`, `Phase*`, `*Migration*`, `*Optimization*`, `*HotPath*`, `*RelocatedHelper*`).

## Writing Deterministic, Non-Flaky Tests in `IndustrialParkTest`
CI runs 200+ test classes in parallel on 2–4 core Windows runners. Follow these rules strictly so tests stay fast and never flake under load:

1. **Never use `Thread.Sleep`, `Task.Delay`, or `SpinWait.SpinUntil` for synchronization or polling.**
   - Use deterministic synchronization primitives instead: `TaskCompletionSource` (with `TaskCreationOptions.RunContinuationsAsynchronously`), `ManualResetEventSlim`, `CountdownEvent`, or `CancellationToken.WaitHandle.WaitOne(...)`.
   - Do not add `await Task.Delay(50)` or `Thread.Sleep(80)` "just to let work settle" — wait on an explicit signal or use `await Task.Yield()` when checking a deterministically blocked state.

2. **Never block ThreadPool threads synchronously.**
   - Never write `await Task.Run(() => manualResetEvent.Wait(...))`, `Task.Wait()`, or `.GetAwaiter().GetResult()` inside async workflows, and never spawn many `Task.Run` tasks that all block on locks or wait handles.
   - Blocking ThreadPool threads starves parallel xUnit workers and causes cascading 30s timeouts in unrelated tests.
   - For async gates, await `TaskCompletionSource.Task.WaitAsync(timeout, ct)`. When a test genuinely needs to verify synchronous lock contention across threads, use a small number (e.g., 2–3) of dedicated background `Thread`s with a `finally` block that always releases the gate.

3. **Never use tight wall-clock timeouts as safety upper bounds.**
   - Avoid 1–5 second upper-bound timeouts (`TimeSpan.FromSeconds(2)`, `TimeSpan.FromSeconds(3)`, `TimeSpan.FromSeconds(5)`) for async/threading waits — under Windows CI contention, legitimate operations can briefly stall.
   - Use generous upper bounds (e.g., `TimeSpan.FromSeconds(30)` or `TimeSpan.FromSeconds(60)`) paired with `TestContext.Current.CancellationToken`.

4. **Avoid unnecessary WinForms STA threads, `Form.Show()`, and `Application.DoEvents()` polling loops.**
   - Test coordinators, state machines, and pure logic directly without creating WinForms `Form`/`Control` instances.
   - When verifying `SynchronizationContext` UI-thread marshaling, use a lightweight single-thread `SynchronizationContext` backed by a `BlockingCollection` and complete the message loop with `TaskContinuationOptions.ExecuteSynchronously` (avoiding an extra `TaskScheduler.Default` ThreadPool hop) instead of `Application.DoEvents(); Thread.Sleep(5);` loops.
   - Reserve `RunOnSta` strictly for tests that directly exercise WinForms controls, dialogs, or handles.

5. **Avoid redundant E2E and duplicate threading/timer tests.**
   - If fast, deterministic unit tests already cover a behavior or threading contract, do not add duplicate E2E tests that spin up extra OS threads, message loops, or real timers for the same contract.
   - Keep at most one focused threading-contract test per coordinator and run data-flow/edge-case tests as plain `async Task` or synchronous unit tests.

6. **Always clean up resources and pass `TestContext.Current.CancellationToken`.**
   - Dispose `Archive`, `Form`, `CancellationTokenSource`, `ManualResetEventSlim`, and coordinators in `using`/`finally` blocks so failed assertions never leak handles or leave background threads running.
