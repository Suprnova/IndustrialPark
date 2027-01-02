# Repository Guidance for Agents and Contributors

## Repository & Solution Overview
- **Solution:** `IndustrialPark.sln` targeting `net10.0-windows` (`LangVersion=preview`).
- **Core app (`IndustrialPark/`):** WinForms + Direct3D 11 (`SharpDX`) level and archive editor for Heavy Iron Studios HIP/HOP games (`Scooby`, `BFBB`, `TSSM`, `Incredibles`, `ROTU`, `Ratatouille`).
- **Companion projects:**
  - `IndustrialParkRandomizer/` (`Randomizer.csproj`): game randomizer WinForms front-end and headless pass pipeline.
  - `IndustrialParkTest/`: xUnit v3 test suite (`IndustrialParkTest.exe`).
  - `Hans/` (save-file editor) and `Updater/` (GitHub release self-updater).
  - Required git submodules: `HipHopTool` (`HipHopFile`, `HipHopTool`) and `RenderWareFile` (`git submodule update --init --recursive`).
- **Build layout & global aliases:** `Directory.Build.targets` stages WinExe dependency DLLs into `Library/` and prunes satellite resource folders. `IndustrialPark/GlobalUsings.cs` aliases core `EvilHop` types (`AssetType`, `LayerType`, `Platform`, `DynamicKind`, `AssetFlags`, `PackFlags`, `EndianReader`/`EndianWriter`, game event enums), `AssetRecord`, and `MessageBox = IndustrialPark.Other.MessageBox`.

## EvilHop v0.12.0 Migration & Asset Architecture
- **Composition over inheritance:** `AssetHost` (`IndustrialPark/Archives/AssetHost.cs`) wraps either a sealed `EvilHop.Assets.Asset` (`EvilHopAsset`) or a transitional legacy `IndustrialPark.Assets.Asset` (`LegacyAsset`) without subclassing EvilHop types or taking WinForms/SharpDX dependencies.
- **Opt-in storage policy:** `EvilHopStoragePolicy` (`Archives/EvilHopStoragePolicy.cs`) governs which assets are stored natively in `AssetRepository` as EvilHop-backed hosts: 82 `SupportState.Typed` asset types, 124 `DynamicKind` values, and opted-in `SupportState.Payload` (`AssetType.BinkVideo`).
- **EvilHop vs. IndustrialPark boundaries:**
  - `EvilHop` (`0.12.0`) owns typed/payload asset models, `AssetCodec`, `AssetSession`, `FormatProfile`, `PayloadAsset`, and container serialization (bridged via `Archives/Container/EvilHopContainerAdapter.cs` and `EvilHopSerializerCache.cs`).
  - `IndustrialPark` owns `Archive`, `ArchiveSession`, `AssetRepository`, `AssetHost`, `AssetService` (legacy codec/build-test path), `TableAssetManager`, `SoundManager`, `AssetFactory`, and `EvilHopPayloadAsset` / `IPayloadBackedAsset` (zero-copy `PayloadAsset` backing for transitional payload wrappers).
  - **Do not propose or assume upstream `EvilHop` package changes** in this repository; implement fixes and workarounds against the pinned `EvilHop` `0.12.0` API surface.
- **`FormatProfile` handling:** `ArchiveSession` and `AssetHost` carry a resolved `FormatProfile`. `FormatProfileDetector` (`Archives/Container/FormatProfileDetector.cs`) detects pre-release/prototype BFBB and Incredibles archive layouts whose headers match retail builds, and `AssetEditors/FormatProfileFieldPolicy.cs` controls profile-conditional inspector fields.
- **Remaining legacy / deferred boundaries:** `AssetCSN` (`AssetType.Cutscene`, unmodeled chunked media in EvilHop), remaining legacy DYNA types under `Assets/DYNA/DynaTypes/` (e.g., `DynaEffectBossBrain`, `DynaEnemyIN2Rat`, `DynaInteractionIceBridge`, `DynaSceneProperties`), `AssetKind.IsJspInfo` (`AssetJSP_INFO`), RenderWare model/texture types (`AssetMODL`, `AssetJSP`, `AssetRWTX`), `AssetSound`, and non-opt-in `PayloadAsset` types stay on transitional legacy models.

## 3D Renderer, Gizmos & Scene State
- **Renderer pipeline (`IndustrialPark/Rendering/`):**
  - `SharpRenderer` (`SharpRenderer.*.cs`) and `SharpDevice` (`SharpDevice.*.cs`) own the D3D11 device, swap chain, shaders (`ShaderPipelineManager`, `Resources/SharpDX/*.hlsl`), selection outlines (`SelectionOutlinePass`), frame passes (`SceneFramePassExecutor`), and device-loss recovery (`DeviceRecoveryCoordinator`).
  - `AssetRenderer` (`AssetRenderer.*.cs`) translates archive assets into `IAssetRenderAdapter` / `IAssetPickAdapter` (`AssetRenderAdapters.cs`, EvilHop + legacy adapters) indexed by `RenderAdapterRegistry` and `ModelAdapterRegistry`.
  - `SceneStateService` centralizes shared scene state across dedicated stores (`LightKitSceneStore`, `FogSceneStore`, `PickupTableSceneStore`, `PickupTypesSceneStore`, `LodTableSceneStore`, `PiptDiffSceneStore`).
- **GPU resource lifecycle & teardown:** Track D3D11 buffers, meshes, and models through `GpuResourceRegistry` and `IGpuResourceOwner` / `ITrackedGpuResourceOwner`; textures go through `TextureManager` (`TextureCatalog`, `TextureRetirementTracker` refcounting/retirement, `TextureSubsetIndex`, `TextureUpdateBatcher`). Always release/retire GPU resources on adapter replacement, archive close, and device reset/teardown.
- **Gizmos (`IndustrialPark/Gizmos/`):** `GizmoManager`, `GizmoTransformEngine`, `GizmoDragSession`, `GizmoDragTransactionCommitter`, placement strategies, and `AssetTransformAdapters` (EvilHop + legacy) handle viewport transforms.
- **Headless boundaries:** Keep math, picking, motion preview, and adapter logic (`PickingMath`, `BoundingBoxMath`, `CameraBasisMath`, `RenderGeometryMath`, `GizmoTransformMath`, `MotionPreviewEvaluator`, scene stores) decoupled from live D3D11 handles so they remain unit-testable without a GPU.

## WinForms UI, Threading & Undo
- **UI modules & coordinator decomposition:**
  - `MainWindow/` (`MainForm.*.cs` + coordinators in `MainWindow/Other/`): workspace, viewport input/picking, docking, keybinds, templates, game launch.
  - `ArchiveEditors/` (`ArchiveEditor.*.cs`, `ArchiveEditorManager`, `WinFormsArchiveHost`, `IArchiveSession`, coordinators in `ArchiveEditors/Other/`): asset list, search, layers, file open/save, import/export, selection, visibility.
  - `AssetEditors/` (`InternalEditor`, `InternalAssetEditor`, `InternalMultiAssetEditor`, specialized model/texture/sound/fly/text editors, `AssetMetadataRegistry`, `AssetEditorManager`): property-grid reflection/metadata overlays and asset tools.
  - Keep WinForms forms thin; put workflow state, planning, and async coordination in headless coordinators/helpers.
- **Modal-owner `MessageBox` routing:** `IndustrialPark/GlobalUsings.cs` routes `MessageBox` to `IndustrialPark.Other.MessageBox` (`ModalOwnerResolver`) so dialogs resolve a live top-level owner instead of detaching behind windows and can be intercepted in tests. Use `ModalOwnerResolver.ShowDialog(...)` for `CommonDialog` instances.
- **UI-thread marshaling & async lifecycle guards:**
  - Use `UiThreadMarshaler` (`Other/Async/UiThreadMarshaler.cs`) for safe cross-thread UI dispatch and `AsyncOperationRunner` / `AsyncProgressCoordinator` / `ShutdownCancellationController` / `FormShutdownStateMachine` for cancellable work and shutdown.
  - Guard post-`await` UI and archive mutations with disposal/closing/busy/generation checks (`ArchiveEditorAsyncGuard`, `InternalEditorAsyncGuardRunner`) so stale continuations never mutate a closed form or replaced archive/asset.
- **Transaction-batched undo (`IndustrialPark/Undo/`):** `UndoBuffer` tracks `IReversibleAction` / `MultiAction` entries (bounded by `DefaultMaxActionCount = 200` and `DefaultMaxSerializedBytes = 256 MiB`). Group multi-step mutations via `TransactionScope` (`ArchiveEditors/TransactionScope.cs`) and `GizmoDragTransactionCommitter`.

## Randomizer & Binary/Import/Export Workflows
- **Randomizer (`IndustrialParkRandomizer/Randomizer/`):** `RandomizerMenu` is a thin WinForms shell over headless orchestration (`Orchestration/`: `RandomizerDirectoryScanner`, `RandomizerLevelBatchRunner`, `RandomizerWarpGraphPlanner`, `RandomizerIniBuilder`, `RandomizerSpecialArchivePatcher`), domain passes (`Passes/`: warp, pickup, transform, visual, texture/model, sound, villain/enemy, progression, cutscene), and `RandomizableArchive` (`RandomizableArchive.EvilHop.cs`).
- **Binary & media I/O pipelines:**
  - **RenderWare & 3D models:** `RenderWareFile` submodule, `Rendering/RenderWare*` (native GC/PS2 decoders & mesh assembly), `Assets/Models/`, `Models/Assimp*` (`AssimpNetter` DFF/BSP/scene import/export), `Models/BSP_IO.cs`, and `Rendering/SceneExportService.cs`.
  - **Textures & audio:** `Archives/Functions/TextureConverter.cs` (`Resources/txdgen_1.0/`), `Archives/SoundManager.cs` and `Archives/Functions/SoundService.cs` (`Resources/vgmstream_ip_fix.zip`, `Resources/FSBank.zip`).
  - **ISO, scripting & emulator tools:** `Ps2IsoTools` (PS2 ISO access), `Scripting/` (Roslyn C# scripting over archives), `Other/Dolphin*` and `Other/GameCubeBanner.cs`.

## Build, CI & Testing Conventions
- **Windows CI (`.github/workflows/build.yml`, `build-release.yml`):** Runs on `windows-2022` (.NET 10.0.x, recursive submodules) with:
  - `dotnet build IndustrialPark.sln --configuration Release --no-restore -m:1`
  - `.\IndustrialParkTest\bin\Release\net10.0-windows\IndustrialParkTest.exe -notrait "Category=Benchmark" -notrait "Category=Allocation"`
- **Linux sandbox limitations:** `net10.0-windows` WinForms/D3D11 UI cannot execute live on Linux. Keep new logic in headless, testable helpers/coordinators so behavior can be verified cleanly on Windows CI and in unit tests.
- **Namespaces & test layout:**
  - `.editorconfig` enforces folder-aligned namespaces (`IDE0130`) across `IndustrialPark/` and `IndustrialParkTest/`, except `IndustrialPark/{Assets,Archives}/**/*.cs` (deferred until EvilHop migration completes).
  - Place every `IndustrialParkTest/` `.cs` file in a matching domain subfolder (`Rendering/`, `Gizmos/`, `MainWindow/`, `ArchiveEditors/`, `AssetEditors/`, `Archives/`, `Assets/`, `Audio/`, `SaveFiles/`, `Randomizer/`, `Undo/`, `Hans/`, `Updater/`, `Infrastructure/`, `TestInfrastructure/`) with `namespace IndustrialParkTest.<Folder>;` (only `GlobalUsings.cs` at root and `Properties/AssemblyInfo.cs` in `Properties/`). Name test files/classes after domain behavior, not historical pass names (`Wave*`, `Phase*`, `*Migration*`, `*Optimization*`, `*HotPath*`, `*RelocatedHelper*`). Shared helpers live in `TestInfrastructure/` (globally imported via `IndustrialParkTest/GlobalUsings.cs`). Enforced by `TestInfrastructure/TestSuiteLayoutGuardTests.cs`.
- **Traits & deterministic xUnit v3 tests (parallel by default across 200+ classes):**
  - Tag timing/allocation tests with `[Trait("Category", "Benchmark")]` or `[Trait("Category", "Allocation")]` without `Skip` or `Explicit = true` (enforced by `BenchmarkAndAllocationTraitConventionTests.cs`).
  - Never use `Thread.Sleep`, `Task.Delay`, or `SpinWait.SpinUntil` for synchronization/polling—use `TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)`, `ManualResetEventSlim`, `CountdownEvent`, or `WaitHandle`.
  - Never block ThreadPool threads synchronously (`Task.Wait()`, `.GetAwaiter().GetResult()`, or `Task.Run(() => waitHandle.Wait())`); use generous upper-bound timeouts (30–60s, not 1–5s) with `TestContext.Current.CancellationToken`.
  - Avoid unnecessary WinForms STA threads (`RunOnSta`), `Form.Show()`, or `Application.DoEvents()` loops—test coordinators directly and reserve STA for tests exercising actual WinForms controls/handles. Always dispose archives, forms, CTS, and coordinators in `using`/`finally` blocks.
