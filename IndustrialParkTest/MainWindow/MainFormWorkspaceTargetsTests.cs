using IndustrialPark;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.MainWindow;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.MainWindow;

public class MainFormWorkspaceTargetsTests
{
    // Control.States bitmasks from System.Windows.Forms.Control
    private const int ControlStateVisible = 0x00000002;
    private const int ControlStateDisposed = 0x00000800;
    private const int ControlStateDisposing = 0x00001000;
    private const int ControlStateTopLevel = 0x00080000;

    private static readonly Action<Control, int> SetControlStateFlagDelegate = CreateSetControlStateFlagDelegate();

    private static Action<Control, int> CreateSetControlStateFlagDelegate()
    {
        FieldInfo stateField = typeof(Control).GetField(
            "_state",
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Unable to locate Control._state field.");

        var dm = new DynamicMethod(
            "SetMainFormControlStateFlag",
            typeof(void),
            [typeof(Control), typeof(int)],
            typeof(Control),
            skipVisibility: true);
        ILGenerator il = dm.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, stateField);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Or);
        il.Emit(OpCodes.Stfld, stateField);
        il.Emit(OpCodes.Ret);
        return (Action<Control, int>)dm.CreateDelegate(typeof(Action<Control, int>));
    }

    private static void SetControlStateFlag(Control control, int flagMask) =>
        SetControlStateFlagDelegate(control, flagMask);

    private static MainForm CreateUninitializedMainForm(SharpRenderer renderer = null)
    {
        var form = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
        SetRenderer(form, renderer);
        return form;
    }

    private static void SetRenderer(MainForm form, SharpRenderer renderer)
    {
        PropertyInfo prop = typeof(MainForm).GetProperty(
            nameof(MainForm.renderer),
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Unable to locate MainForm.renderer property.");
        MethodInfo setter = prop.GetSetMethod(nonPublic: true)
            ?? throw new InvalidOperationException("Unable to locate MainForm.renderer setter.");
        setter.Invoke(form, [renderer]);
    }

    private static void SetPrivateField(MainForm form, string fieldName, object value)
    {
        FieldInfo field = typeof(MainForm).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Unable to locate MainForm.{fieldName} field.");
        field.SetValue(form, value);
    }

    private static SharpRenderer CreateIsolatedHeadlessRenderer() =>
        new SharpRenderer(
            assets: null,
            textureProvider: null,
            viewportHost: null,
            visibility: new AssetVisibilityState(),
            sceneState: new SceneStateService(),
            gpuResources: new GpuResourceRegistry());

    [Fact]
    public void ProjectWorkspaceTarget_IsDisposed_ReturnsTrueWhenFormIsDisposingOrDisposed()
    {
        MainForm liveForm = CreateUninitializedMainForm();
        IProjectWorkspaceTarget liveTarget = liveForm.CreateProjectWorkspaceTarget();
        Assert.False(liveTarget.IsDisposed);

        MainForm disposingForm = CreateUninitializedMainForm();
        SetControlStateFlag(disposingForm, ControlStateDisposing);
        IProjectWorkspaceTarget disposingTarget = disposingForm.CreateProjectWorkspaceTarget();
        Assert.True(disposingForm.Disposing);
        Assert.False(disposingForm.IsDisposed);
        Assert.True(disposingTarget.IsDisposed);

        MainForm disposedForm = CreateUninitializedMainForm();
        SetControlStateFlag(disposedForm, ControlStateDisposed);
        IProjectWorkspaceTarget disposedTarget = disposedForm.CreateProjectWorkspaceTarget();
        Assert.True(disposedForm.IsDisposed);
        Assert.True(disposedTarget.IsDisposed);
    }

    [Fact]
    public void ProjectWorkspaceTarget_NullAndDisposedRenderer_ReturnsSafeDefaultsAndNoOpsWrites()
    {
        // 1. Null renderer
        MainForm nullRendererForm = CreateUninitializedMainForm(renderer: null);
        IProjectWorkspaceTarget nullTarget = nullRendererForm.CreateProjectWorkspaceTarget();

        AssertProjectFallbackDefaults(nullTarget);
        ExerciseProjectWritesWithoutThrowing(nullTarget);
        AssertProjectFallbackDefaults(nullTarget);

        // 2. Live renderer with null Camera and null Assets
        using SharpRenderer partialRenderer = CreateIsolatedHeadlessRenderer();
        partialRenderer.Camera = null;
        partialRenderer.Assets = null;
        MainForm partialForm = CreateUninitializedMainForm(partialRenderer);
        IProjectWorkspaceTarget partialTarget = partialForm.CreateProjectWorkspaceTarget();

        Assert.False(partialTarget.PauseMatrixRecalculation);
        Assert.Equal(Vector3.Zero, partialTarget.CameraPosition);
        Assert.Equal(0f, partialTarget.CameraYaw);
        Assert.Equal(0f, partialTarget.CameraPitch);
        Assert.Equal(SharpCamera.DEFAULT_FOV, partialTarget.CameraFieldOfView);
        Assert.Equal(SharpCamera.DEFAULT_FAR_PLANE, partialTarget.CameraFarPlane);
        ExerciseProjectWritesWithoutThrowing(partialTarget);

        // 3. Disposed renderer
        SharpRenderer disposedRenderer = CreateIsolatedHeadlessRenderer();
        disposedRenderer.Assets.PauseMatrixRecalculation = true;
        disposedRenderer.Camera.SetPosition(new Vector3(10f, 20f, 30f));
        disposedRenderer.Camera.Yaw = 45f;
        disposedRenderer.Camera.Pitch = 15f;
        disposedRenderer.Camera.FieldOfView = 75f;
        disposedRenderer.Camera.FarPlane = 5000f;
        disposedRenderer.backgroundColor = new Color4(0.5f, 0.4f, 0.3f, 1f);
        disposedRenderer.colors = RendererColors.Classic;
        disposedRenderer.isDrawingUI = true;
        disposedRenderer.Dispose();
        Assert.True(disposedRenderer.IsDisposed);

        MainForm disposedRendererForm = CreateUninitializedMainForm(disposedRenderer);
        IProjectWorkspaceTarget disposedTarget = disposedRendererForm.CreateProjectWorkspaceTarget();

        AssertProjectFallbackDefaults(disposedTarget);
        ExerciseProjectWritesWithoutThrowing(disposedTarget);
        AssertProjectFallbackDefaults(disposedTarget);
        // Disposed renderer state must remain untouched by no-op setters
        Assert.True(disposedRenderer.Assets.PauseMatrixRecalculation);
        Assert.Equal(new Vector3(10f, 20f, 30f), disposedRenderer.Camera.Position);
        Assert.Equal(new Color4(0.5f, 0.4f, 0.3f, 1f), disposedRenderer.backgroundColor);
        Assert.True(disposedRenderer.isDrawingUI);
    }

    [Fact]
    public void ProjectWorkspaceTarget_LiveRenderer_UsesInstanceRendererAndIgnoresProgramRenderer()
    {
        SharpRenderer previousProgramRenderer = Program.Renderer;
        using SharpRenderer instanceRenderer = CreateIsolatedHeadlessRenderer();
        using SharpRenderer unrelatedProgramRenderer = CreateIsolatedHeadlessRenderer();
        unrelatedProgramRenderer.Assets.PauseMatrixRecalculation = true;
        unrelatedProgramRenderer.backgroundColor = new Color4(0.9f, 0.1f, 0.1f, 1f);

        try
        {
            Program.Renderer = unrelatedProgramRenderer;

            MainForm form = CreateUninitializedMainForm(instanceRenderer);
            using var uiModeItem = new ToolStripMenuItem();
            SetPrivateField(form, "uIModeToolStripMenuItem", uiModeItem);
            IProjectWorkspaceTarget target = form.CreateProjectWorkspaceTarget();

            // Reads must come from instanceRenderer, not Program.Renderer
            Assert.False(target.PauseMatrixRecalculation);
            Assert.NotEqual(unrelatedProgramRenderer.backgroundColor, target.BackgroundColor);

            // Writes must target instanceRenderer and leave Program.Renderer untouched
            var expectedPos = new Vector3(1f, 2f, 3f);
            var expectedBg = new Color4(0.2f, 0.3f, 0.4f, 1f);
            var expectedColors = RendererColors.Classic;

            target.PauseMatrixRecalculation = true;
            target.CameraPosition = expectedPos;
            target.CameraYaw = 90f;
            target.CameraPitch = -20f;
            target.CameraFieldOfView = 70f;
            target.CameraFarPlane = 2500f;
            target.BackgroundColor = expectedBg;
            target.Colors = expectedColors;
            target.IsDrawingUI = true;
            target.RecalculateAllMatrices();

            Assert.True(instanceRenderer.Assets.PauseMatrixRecalculation);
            Assert.Equal(expectedPos, target.CameraPosition);
            Assert.Equal(expectedPos, instanceRenderer.Camera.Position);
            Assert.Equal(90f, target.CameraYaw);
            Assert.Equal(-20f, target.CameraPitch);
            Assert.Equal(70f, target.CameraFieldOfView);
            Assert.Equal(2500f, target.CameraFarPlane);
            Assert.Equal(expectedBg, target.BackgroundColor);
            Assert.Equal(expectedBg, instanceRenderer.backgroundColor);
            Assert.Equal(expectedColors, target.Colors);
            Assert.Equal(expectedColors, instanceRenderer.colors);
            Assert.True(target.IsDrawingUI);
            Assert.True(instanceRenderer.isDrawingUI);
            Assert.True(uiModeItem.Checked);

            // Even when Program.Renderer is null, instanceRenderer continues working
            Program.Renderer = null;
            target.PauseMatrixRecalculation = false;
            target.RecalculateAllMatrices();
            Assert.False(target.PauseMatrixRecalculation);
            Assert.Equal(expectedBg, target.BackgroundColor);

            // Unrelated Program.Renderer was never modified
            Assert.True(unrelatedProgramRenderer.Assets.PauseMatrixRecalculation);
            Assert.Equal(new Color4(0.9f, 0.1f, 0.1f, 1f), unrelatedProgramRenderer.backgroundColor);
        }
        finally
        {
            Program.Renderer = previousProgramRenderer;
        }
    }

    [Fact]
    public void SettingsWorkspaceTarget_NullAndDisposedRenderer_ReturnsSafeDefaultsAndNoOpsWrites()
    {
        // 1. Null renderer
        MainForm nullRendererForm = CreateUninitializedMainForm(renderer: null);
        ISettingsWorkspaceTarget nullTarget = nullRendererForm.CreateSettingsWorkspaceTarget();

        AssertSettingsFallbackDefaults(nullTarget);
        ExerciseSettingsWritesWithoutThrowing(nullTarget);
        AssertSettingsFallbackDefaults(nullTarget);

        // 2. Live renderer with null Camera
        using SharpRenderer nullCameraRenderer = CreateIsolatedHeadlessRenderer();
        nullCameraRenderer.Camera = null;
        MainForm nullCameraForm = CreateUninitializedMainForm(nullCameraRenderer);
        ISettingsWorkspaceTarget nullCameraTarget = nullCameraForm.CreateSettingsWorkspaceTarget();

        Assert.Equal(SharpCamera.DEFAULT_SPEED, nullCameraTarget.CameraSpeed);
        Assert.Equal(SharpCamera.DEFAULT_SPEED_ROT, nullCameraTarget.CameraSpeedRot);
        nullCameraTarget.CameraSpeed = 50f;
        nullCameraTarget.CameraSpeedRot = 45f;
        Assert.Equal(SharpCamera.DEFAULT_SPEED, nullCameraTarget.CameraSpeed);
        Assert.Equal(SharpCamera.DEFAULT_SPEED_ROT, nullCameraTarget.CameraSpeedRot);

        // 3. Disposed renderer
        SharpRenderer disposedRenderer = CreateIsolatedHeadlessRenderer();
        disposedRenderer.SceneState.RenderBasedOnLodt = true;
        disposedRenderer.SceneState.RenderBasedOnPipt = false;
        disposedRenderer.WireframeWidgets = true;
        disposedRenderer.Visibility.FogHidden = true;
        disposedRenderer.colors = RendererColors.Classic;
        disposedRenderer.Camera.Speed = 88f;
        disposedRenderer.Camera.SpeedRot = 77f;
        disposedRenderer.Dispose();
        Assert.True(disposedRenderer.IsDisposed);

        MainForm disposedForm = CreateUninitializedMainForm(disposedRenderer);
        ISettingsWorkspaceTarget disposedTarget = disposedForm.CreateSettingsWorkspaceTarget();

        AssertSettingsFallbackDefaults(disposedTarget);
        ExerciseSettingsWritesWithoutThrowing(disposedTarget);
        AssertSettingsFallbackDefaults(disposedTarget);
        // Disposed renderer state must remain untouched by no-op setters
        Assert.True(disposedRenderer.SceneState.RenderBasedOnLodt);
        Assert.False(disposedRenderer.SceneState.RenderBasedOnPipt);
        Assert.True(disposedRenderer.WireframeWidgets);
        Assert.True(disposedRenderer.Visibility.FogHidden);
        Assert.Equal(88f, disposedRenderer.Camera.Speed);
        Assert.Equal(77f, disposedRenderer.Camera.SpeedRot);
    }

    [Fact]
    public void SettingsWorkspaceTarget_LiveRenderer_ReadsAndWritesInstanceRenderer()
    {
        using SharpRenderer renderer = CreateIsolatedHeadlessRenderer();
        MainForm form = CreateUninitializedMainForm(renderer);
        using var lodtItem = new ToolStripMenuItem();
        using var piptItem = new ToolStripMenuItem();
        using var minfItem = new ToolStripMenuItem();
        using var wireframeItem = new ToolStripMenuItem();
        using var fogItem = new ToolStripMenuItem();
        SetPrivateField(form, "useLODTForRenderingToolStripMenuItem", lodtItem);
        SetPrivateField(form, "usePIPTForRenderingToolStripMenuItem", piptItem);
        SetPrivateField(form, "drawOnlyFirstMINFReferenceToolStripMenuItem", minfItem);
        SetPrivateField(form, "wireframeWidgetsToolStripMenuItem", wireframeItem);
        SetPrivateField(form, "fogToolStripMenuItem", fogItem);

        ISettingsWorkspaceTarget target = form.CreateSettingsWorkspaceTarget();

        target.RenderBasedOnLodt = true;
        target.RenderBasedOnPipt = false;
        target.DrawOnlyFirstMinf = true;
        target.WireframeWidgets = true;
        target.Fog = false;
        target.Colors = RendererColors.Classic;
        target.CameraSpeed = 42f;
        target.CameraSpeedRot = 24f;

        Assert.True(target.RenderBasedOnLodt);
        Assert.True(renderer.SceneState.RenderBasedOnLodt);
        Assert.True(lodtItem.Checked);

        Assert.False(target.RenderBasedOnPipt);
        Assert.False(renderer.SceneState.RenderBasedOnPipt);
        Assert.False(piptItem.Checked);

        Assert.True(target.DrawOnlyFirstMinf);
        Assert.True(renderer.SceneState.DrawOnlyFirstMinf);
        Assert.True(minfItem.Checked);

        Assert.True(target.WireframeWidgets);
        Assert.True(renderer.WireframeWidgets);
        Assert.True(wireframeItem.Checked);

        Assert.False(target.Fog);
        Assert.True(renderer.Visibility.FogHidden);
        Assert.False(fogItem.Checked);

        Assert.Equal(RendererColors.Classic, target.Colors);
        Assert.Equal(RendererColors.Classic, renderer.colors);
        Assert.Equal(42f, target.CameraSpeed);
        Assert.Equal(42f, renderer.Camera.Speed);
        Assert.Equal(24f, target.CameraSpeedRot);
        Assert.Equal(24f, renderer.Camera.SpeedRot);
    }

    [Fact]
    public void WorkspaceTargets_AllFourAlertCallbacks_ResolveModalOwnerFromMainForm()
    {
        MainForm liveForm = CreateUninitializedMainForm();
        SetControlStateFlag(liveForm, ControlStateVisible | ControlStateTopLevel);
        Assert.True(liveForm.TopLevel);
        ISettingsWorkspaceTarget settingsTarget = liveForm.CreateSettingsWorkspaceTarget();
        IProjectWorkspaceTarget projectTarget = liveForm.CreateProjectWorkspaceTarget();

        var calls = new List<(IWin32Window Owner, string Text, string Caption, MessageBoxButtons? Buttons, MessageBoxIcon? Icon)>();

        // Use identity ownerResolver so we capture the exact IWin32Window passed into MessageBox.Show(...).
        using (IndustrialPark.Other.MessageBox.OverrideForTesting(
            (resolvedOwner, text, caption, buttons, icon, _) =>
            {
                calls.Add((resolvedOwner, text, caption, buttons, icon));
                return DialogResult.OK;
            },
            ownerResolver: owner => owner))
        {
            settingsTarget.OnProjectNetworkPathBlocked(@"\\server\share\project.json");
            projectTarget.OnProjectVersionMismatch(1, 2);
            projectTarget.OnArchiveFileNotFound(@"C:\missing\level.hip");
            projectTarget.OnArchiveNetworkPathBlocked(@"\\server\share\level.hip");
        }

        Assert.Equal(4, calls.Count);
        Assert.All(calls, call => Assert.Same(liveForm, call.Owner));

        Assert.Equal("Blocked Network Path", calls[0].Caption);
        Assert.Contains(@"\\server\share\project.json", calls[0].Text, StringComparison.Ordinal);
        Assert.Equal(MessageBoxButtons.OK, calls[0].Buttons);
        Assert.Equal(MessageBoxIcon.Warning, calls[0].Icon);

        Assert.Equal("Warning", calls[1].Caption);
        Assert.Equal(MessageBoxButtons.OK, calls[1].Buttons);
        Assert.Equal(MessageBoxIcon.Warning, calls[1].Icon);

        Assert.Equal("File not Found", calls[2].Caption);
        Assert.Contains(@"C:\missing\level.hip", calls[2].Text, StringComparison.Ordinal);
        Assert.Equal(MessageBoxButtons.OK, calls[2].Buttons);
        Assert.Equal(MessageBoxIcon.Error, calls[2].Icon);

        Assert.Equal("Blocked Network Path", calls[3].Caption);
        Assert.Contains(@"\\server\share\level.hip", calls[3].Text, StringComparison.Ordinal);
        Assert.Equal(MessageBoxButtons.OK, calls[3].Buttons);
        Assert.Equal(MessageBoxIcon.Warning, calls[3].Icon);

        // Disposing/disposed forms must not be returned as owners by ModalOwnerResolver.Resolve(form).
        MainForm disposingForm = CreateUninitializedMainForm();
        SetControlStateFlag(disposingForm, ControlStateVisible | ControlStateTopLevel | ControlStateDisposing);
        Assert.True(disposingForm.TopLevel);
        ISettingsWorkspaceTarget disposingSettingsTarget = disposingForm.CreateSettingsWorkspaceTarget();
        IProjectWorkspaceTarget disposingProjectTarget = disposingForm.CreateProjectWorkspaceTarget();

        calls.Clear();
        using (IndustrialPark.Other.MessageBox.OverrideForTesting(
            (resolvedOwner, text, caption, buttons, icon, _) =>
            {
                calls.Add((resolvedOwner, text, caption, buttons, icon));
                return DialogResult.OK;
            },
            ownerResolver: owner => owner))
        {
            disposingSettingsTarget.OnProjectNetworkPathBlocked(@"\\server\share\project.json");
            disposingProjectTarget.OnProjectVersionMismatch(1, 2);
            disposingProjectTarget.OnArchiveFileNotFound(@"C:\missing\level.hip");
            disposingProjectTarget.OnArchiveNetworkPathBlocked(@"\\server\share\level.hip");
        }

        Assert.Equal(4, calls.Count);
        Assert.All(calls, call => Assert.NotSame(disposingForm, call.Owner));
    }

    private static void AssertProjectFallbackDefaults(IProjectWorkspaceTarget target)
    {
        Assert.False(target.PauseMatrixRecalculation);
        Assert.Equal(Vector3.Zero, target.CameraPosition);
        Assert.Equal(0f, target.CameraYaw);
        Assert.Equal(0f, target.CameraPitch);
        Assert.Equal(SharpCamera.DEFAULT_FOV, target.CameraFieldOfView);
        Assert.Equal(SharpCamera.DEFAULT_FAR_PLANE, target.CameraFarPlane);
        Assert.Equal(SharpRenderer.defaultBackgroundColor, target.BackgroundColor);
        Assert.Equal(default(RendererColors), target.Colors);
        Assert.False(target.IsDrawingUI);
    }

    private static void ExerciseProjectWritesWithoutThrowing(IProjectWorkspaceTarget target)
    {
        target.PauseMatrixRecalculation = true;
        target.RecalculateAllMatrices();
        target.CameraPosition = new Vector3(4f, 5f, 6f);
        target.CameraYaw = 123f;
        target.CameraPitch = 45f;
        target.CameraFieldOfView = 90f;
        target.CameraFarPlane = 3000f;
        target.BackgroundColor = new Color4(1f, 0f, 0f, 1f);
        target.Colors = RendererColors.Default;
        target.IsDrawingUI = true;
    }

    private static void AssertSettingsFallbackDefaults(ISettingsWorkspaceTarget target)
    {
        Assert.False(target.RenderBasedOnLodt);
        Assert.True(target.RenderBasedOnPipt);
        Assert.False(target.WireframeWidgets);
        Assert.True(target.Fog);
        Assert.Equal(default(RendererColors), target.Colors);
        Assert.Equal(SharpCamera.DEFAULT_SPEED, target.CameraSpeed);
        Assert.Equal(SharpCamera.DEFAULT_SPEED_ROT, target.CameraSpeedRot);
    }

    private static void ExerciseSettingsWritesWithoutThrowing(ISettingsWorkspaceTarget target)
    {
        target.RenderBasedOnLodt = true;
        target.RenderBasedOnPipt = false;
        target.WireframeWidgets = true;
        target.Fog = false;
        target.Colors = RendererColors.Default;
        target.CameraSpeed = 99f;
        target.CameraSpeedRot = 88f;
    }
}
