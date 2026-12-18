using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace IndustrialPark;

/// <summary>
/// Coordinates the ordered release of all GPU resources, in-place D3D11 device recreation,
/// and ordered rebuild of renderer resources and <see cref="IGpuResourceOwner"/> instances.
/// </summary>
public static class DeviceRecoveryCoordinator
{
    public static bool TryRecover(
        SharpRenderer renderer,
        IEnumerable<IGpuResourceOwner> releaseOwners,
        Action releaseShaders,
        Action releaseDefaultTextures,
        Action releaseWidgetMeshes,
        Action releaseTrackedBuffers,
        Action recreateDevice,
        Action rebuildDefaultTextures,
        Action rebuildShaders,
        Action rebuildWidgetMeshes,
        IGpuResourceOwner textureOwner,
        IGpuResourceOwner assetOwner,
        IEnumerable<IGpuResourceOwner> additionalRebuildOwners = null)
    {
        ArgumentNullException.ThrowIfNull(recreateDevice);

        // 1. Release all GPU resources tied to the lost device before recreating it.
        var released = new HashSet<IGpuResourceOwner>(ReferenceEqualityComparer.Instance);
        if (releaseOwners != null)
        {
            foreach (var owner in releaseOwners)
            {
                if (owner != null && released.Add(owner))
                    SafeInvoke(owner.ReleaseGpuResources);
            }
        }

        if (textureOwner != null && released.Add(textureOwner))
            SafeInvoke(textureOwner.ReleaseGpuResources);

        if (assetOwner != null && released.Add(assetOwner))
            SafeInvoke(assetOwner.ReleaseGpuResources);

        if (additionalRebuildOwners != null)
        {
            foreach (var owner in additionalRebuildOwners)
            {
                if (owner != null && released.Add(owner))
                    SafeInvoke(owner.ReleaseGpuResources);
            }
        }

        SafeInvoke(releaseShaders);
        SafeInvoke(releaseDefaultTextures);
        SafeInvoke(releaseWidgetMeshes);
        SafeInvoke(releaseTrackedBuffers);

        // 2. Recreate the D3D11 device, swap chain, render targets, and state caches in place.
        try
        {
            recreateDevice();
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"D3D11 device recreation failed: {ex.Message}");
            return false;
        }

        // 3. Rebuild renderer resources and IGpuResourceOwner instances in strict dependency order.
        var rollbackActions = new List<Action>();
        try
        {
            if (rebuildDefaultTextures != null)
            {
                rebuildDefaultTextures();
                if (releaseDefaultTextures != null)
                    rollbackActions.Add(releaseDefaultTextures);
            }

            if (rebuildShaders != null)
            {
                rebuildShaders();
                if (releaseShaders != null)
                    rollbackActions.Add(releaseShaders);
            }

            if (rebuildWidgetMeshes != null)
            {
                rebuildWidgetMeshes();
                if (releaseWidgetMeshes != null)
                    rollbackActions.Add(releaseWidgetMeshes);
            }

            var rebuilt = new HashSet<IGpuResourceOwner>(ReferenceEqualityComparer.Instance);
            if (textureOwner != null && rebuilt.Add(textureOwner))
            {
                textureOwner.RebuildGpuResources(renderer);
                rollbackActions.Add(textureOwner.ReleaseGpuResources);
            }

            if (assetOwner != null && rebuilt.Add(assetOwner))
            {
                assetOwner.RebuildGpuResources(renderer);
                rollbackActions.Add(assetOwner.ReleaseGpuResources);
            }

            if (additionalRebuildOwners != null)
            {
                foreach (var owner in additionalRebuildOwners)
                {
                    if (owner != null && rebuilt.Add(owner))
                    {
                        owner.RebuildGpuResources(renderer);
                        rollbackActions.Add(owner.ReleaseGpuResources);
                    }
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"D3D11 resource rebuild failed after device recreation: {ex.Message}");
            for (int i = rollbackActions.Count - 1; i >= 0; i--)
                SafeInvoke(rollbackActions[i]);
            return false;
        }
    }

    private static void SafeInvoke(Action action)
    {
        if (action == null)
            return;

        try
        {
            action();
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Ignoring exception during GPU resource release: {ex.Message}");
        }
    }
}
