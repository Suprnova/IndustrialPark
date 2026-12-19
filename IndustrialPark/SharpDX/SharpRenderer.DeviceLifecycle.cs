using SharpDX;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

namespace IndustrialPark;

public partial class SharpRenderer
{
    public void RegisterGpuResourceOwner(IGpuResourceOwner owner)
    {
        if (owner == null)
            return;

        _additionalResourceOwners ??= new List<IGpuResourceOwner>();
        if (!_additionalResourceOwners.Contains(owner))
            _additionalResourceOwners.Add(owner);
    }

    public void UnregisterGpuResourceOwner(IGpuResourceOwner owner)
    {
        if (owner == null || _additionalResourceOwners == null)
            return;

        _additionalResourceOwners.Remove(owner);
    }

    internal void HandleDeviceLoss(DxgiDeviceLossKind reason)
    {
        if (reason == DxgiDeviceLossKind.None || IsDeviceLost)
            return;

        _recoveryState = RenderLoopPolicy.BeginDeviceRecovery(_recoveryState, reason);
        _lastRecoveryAttemptTimestamp = Stopwatch.GetTimestamp();
        IsOccluded = false;
        _shaderPipeline.ResetSubsetBufferCaches();
        if (stopwatch != null && stopwatch.IsRunning)
            stopwatch.Reset();

        DeviceLost?.Invoke(reason);
        RecoveryStateChanged?.Invoke(_recoveryState);
    }

    public void RequestManualDeviceReset()
    {
        if (disposed || (device == null && RecoveryAttemptOverride == null))
            return;

        _recoveryState = RenderLoopPolicy.RequestManualRecovery(_recoveryState);
        _lastRecoveryAttemptTimestamp = 0;
        IsOccluded = false;
        if (stopwatch != null && stopwatch.IsRunning)
            stopwatch.Reset();

        RecoveryStateChanged?.Invoke(_recoveryState);
    }

    public bool TryRecoverDevice()
    {
        if (disposed)
            return false;

        if (RecoveryAttemptOverride != null)
            return RecoveryAttemptOverride();

        if (device == null)
            return false;

        var textureOwner = textureProvider as IGpuResourceOwner;
        bool recovered = DeviceRecoveryCoordinator.TryRecover(
            renderer: this,
            releaseOwners: _additionalResourceOwners,
            releaseShaders: DisposeShaders,
            releaseDefaultTextures: DisposeDefaultTextures,
            releaseWidgetMeshes: DisposeModels,
            releaseTrackedBuffers: DisposeTrackedBuffers,
            recreateDevice: () =>
            {
                device.RecreateDevice();
                device.TextureProvider = textureProvider;
                device.MeshRegistry = completeMeshList;
            },
            rebuildDefaultTextures: LoadTexture,
            rebuildShaders: SetSharpShader,
            rebuildWidgetMeshes: LoadModels,
            textureOwner: textureOwner,
            assetOwner: Assets,
            additionalRebuildOwners: _additionalResourceOwners);

        if (recovered && device.Control != null && !device.Control.IsDisposed)
            Camera.AspectRatio = ComputeSafeAspectRatio(device.Control.ClientSize.Width, device.Control.ClientSize.Height);

        return recovered;
    }

    public void SetSharpShader()
    {
        if (disposed)
            throw new ObjectDisposedException(nameof(SharpRenderer));
        if (device == null)
            throw new InvalidOperationException("Cannot load shaders before Direct3D 11 device is initialized.");

        string resourcesFolder = viewportHost?.ResourcesFolder ?? Path.Combine(Application.StartupPath, "Resources");
        _shaderPipeline.LoadShaders(device, resourcesFolder);
    }

    public void LoadTexture()
    {
        if (disposed)
            throw new ObjectDisposedException(nameof(SharpRenderer));
        if (device == null)
            throw new InvalidOperationException("Cannot load default textures before Direct3D 11 device is initialized.");

        if (whiteDefault == null || whiteDefault.IsDisposed)
            whiteDefault = TextureRenderer.CreateWhiteDefault(device.Device);
        device.WhiteDefault = whiteDefault;
        if (arrowDefault == null || arrowDefault.IsDisposed)
            arrowDefault = TextureRenderer.CreateArrowDefault(device.Device);
    }

    public void LoadModels()
    {
        if (disposed)
            throw new ObjectDisposedException(nameof(SharpRenderer));

        _widgetRenderer.LoadModels(device, GpuResources);
    }

    public void CreatePlaneMesh() => _widgetRenderer.CreatePlaneMesh(device);

    private void DisposeShaders() => _shaderPipeline.Dispose();

    private void DisposeDefaultTextures()
    {
        Utilities.Dispose(ref arrowDefault);
        Utilities.Dispose(ref whiteDefault);
        if (device != null)
            device.WhiteDefault = null;
    }

    private void DisposeModels() => _widgetRenderer.DisposeModels(GpuResources);

    private void DisposeTrackedBuffers()
    {
        completeMeshList?.DisposeAll();
        GpuResources?.DisposeAll();
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;

        if (_additionalResourceOwners != null)
        {
            var ownersSnapshot = _additionalResourceOwners.ToArray();
            _additionalResourceOwners.Clear();
            foreach (var owner in ownersSnapshot)
            {
                if (owner == null || ReferenceEquals(owner, Assets) || ReferenceEquals(owner, textureProvider))
                    continue;
                try
                {
                    owner.ReleaseGpuResources();
                }
                catch (Exception ex)
                {
                    Trace.TraceWarning($"Ignoring exception while releasing GPU resource owner during dispose: {ex.Message}");
                }
            }
        }

        Assets?.ReleaseGpuResources();
        if (textureProvider is IGpuResourceOwner textureOwner)
            textureOwner.ReleaseGpuResources();
        else
            textureProvider?.DisposeTextures();

        DisposeDefaultTextures();
        DisposeModels();
        DisposeShaders();
        DisposeTrackedBuffers();

        GpuResources.Dispose();
        device?.Dispose();
    }
}
