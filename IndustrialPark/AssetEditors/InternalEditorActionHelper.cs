using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.Rendering;

namespace IndustrialPark.AssetEditors;

public readonly record struct EditorModalContext(
    long Generation,
    AssetHost ExpectedHost,
    Archive ExpectedArchive);

public static class InternalEditorActionHelper
{
    public static bool IsClosedOrDisposing(bool isClosed, bool isDisposed, bool isDisposing) =>
        isClosed || isDisposed || isDisposing;

    public static bool CanStartModalAction(
        bool isClosed,
        bool isDisposed,
        bool isBusy,
        AssetHost currentHost,
        Archive currentArchive = null,
        bool requireArchive = false) =>
        !isClosed &&
        !isDisposed &&
        !isBusy &&
        currentHost != null &&
        (!requireArchive || currentArchive != null);

    public static bool CanContinueModalAction(bool isAssetCurrent, bool isBusy) =>
        isAssetCurrent && !isBusy;

    public static bool CanContinueModalAction(
        EditorModalContext context,
        bool isClosed,
        bool isDisposed,
        bool isBusy,
        long currentGeneration,
        AssetHost currentHost,
        Archive currentArchive = null,
        bool requireArchive = false)
    {
        bool isAssetCurrent =
            !isClosed &&
            !isDisposed &&
            context.ExpectedHost != null &&
            currentGeneration == context.Generation &&
            ReferenceEquals(currentHost, context.ExpectedHost) &&
            (!requireArchive || (context.ExpectedArchive != null && ReferenceEquals(currentArchive, context.ExpectedArchive)));

        return CanContinueModalAction(isAssetCurrent, isBusy);
    }

    public static bool CanOpenEditorAfterHeaderEdit(
        EditorModalContext context,
        bool isEditorBusy,
        bool isArchiveEditorDisposed,
        bool isArchiveEditorBusyOrClosing,
        long currentGeneration,
        AssetHost currentHost,
        Archive currentArchive = null,
        bool requireArchive = false) =>
        !isEditorBusy &&
        !isArchiveEditorDisposed &&
        !isArchiveEditorBusyOrClosing &&
        context.ExpectedHost != null &&
        currentGeneration == context.Generation &&
        ReferenceEquals(currentHost, context.ExpectedHost) &&
        (!requireArchive || (context.ExpectedArchive != null && ReferenceEquals(currentArchive, context.ExpectedArchive)));

    public static bool CanDockAssetEditor(Asset asset) =>
        asset is not (AssetSound or AssetRenderWareModel);

    public static bool CanDockAssetEditor(AssetHost host)
    {
        if (host == null)
            return false;

        if (host.LegacyAsset != null)
            return CanDockAssetEditor(host.LegacyAsset);

        return host.AssetType switch
        {
            AssetType.Sound or AssetType.StreamingSound or AssetType.Model or AssetType.BSP => false,
            AssetType.JSP => host.AssetKind.IsJspInfo,
            _ => true,
        };
    }

    internal static bool CanViewAssetHost(AssetHost host)
    {
        if (host == null)
            return false;

        if (host.LegacyAsset != null)
            return host.LegacyAsset is IPositionableAsset;

        if (host.EvilHopAsset is EvilHop.Assets.SoundFXAsset { Positional: false })
            return false;

        return DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host)?.IsPositionable == true;
    }

    internal static string BuildWikiUrl(AssetHost host, Asset legacyAsset = null)
    {
        if (host == null)
            return null;

        var code = host.AssetType.GetCode();
        if (host.AssetType == AssetType.Dynamic)
        {
            var typeString = (legacyAsset ?? host.LegacyAsset)?.TypeString
                ?? (host.AssetKind.DynamicKind is { } dynamicKind
                    ? DynamicKindWikiSlugTable.GetWikiSlugOrFallback(dynamicKind)
                    : null);
            if (!string.IsNullOrEmpty(typeString))
                code += $"/{typeString}";
        }

        return AboutBox.WikiLink + code;
    }

    internal static bool TryRunConfirmedAction(
        Func<bool> canStart,
        Func<bool> confirm,
        Func<bool> canApplyAfterConfirm,
        Action apply,
        Action<Exception> onError = null)
    {
        if (canStart?.Invoke() != true)
            return false;

        if (confirm?.Invoke() != true)
            return false;

        if (canApplyAfterConfirm?.Invoke() != true)
            return false;

        try
        {
            apply?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            onError?.Invoke(ex);
            return false;
        }
    }

    internal static bool TryOpenWikiUrl(
        string url,
        Action<ProcessStartInfo> startProcess,
        Action<Exception> onError = null)
    {
        if (string.IsNullOrWhiteSpace(url) || startProcess == null)
            return false;

        try
        {
            startProcess(new ProcessStartInfo() { FileName = url, UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            onError?.Invoke(ex);
            return false;
        }
    }

    internal static bool TryEditHeader(
        AssetHost host,
        Func<AssetHost, AssetHost> editHeader,
        Action<AssetHost> openEditor,
        Func<bool> canStart = null,
        Func<bool> canOpenEditor = null)
    {
        if (canStart != null && !canStart())
            return false;

        if (host == null || editHeader == null)
            return false;

        if (editHeader(host) is AssetHost newHost)
        {
            if (canOpenEditor != null && !canOpenEditor())
                return false;

            openEditor?.Invoke(newHost);
            return true;
        }

        return false;
    }

    internal static bool TryViewHost(AssetHost host, SharpCamera camera, AssetRenderer assetRenderer = null)
    {
        if (!CanViewAssetHost(host) || camera == null)
            return false;

        camera.ShowAssetOnViewport(host, assetRenderer);
        return true;
    }

    internal static string SerializeHostForClipboard(AssetHost host, Archive archive)
    {
        if (host == null || archive == null)
            return null;

        var clipboard = AssetService.AssetHostsToClipboard([host], archive.Platform, archive.GetSoundData);
        return JsonConvert.SerializeObject(clipboard, Formatting.None);
    }

    internal static string SerializeHostHierarchyForClipboard(AssetHost host, Archive archive, IArchiveWorkspaceHost workspace = null)
    {
        if (host == null || archive == null)
            return null;

        List<AssetHost> hosts = [.. AssetService.GetAssetHostsAndHierarchy([host], workspace)];
        var clipboard = AssetService.AssetHostsToClipboard(hosts, archive.Platform, archive.GetSoundData);
        return JsonConvert.SerializeObject(clipboard, Formatting.None);
    }
}
