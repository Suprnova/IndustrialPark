using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using IndustrialPark.Undo;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Dialogs;

namespace IndustrialPark.ArchiveEditors;

public sealed class WinFormsArchiveHost : IArchiveHost
{
    public static WinFormsArchiveHost Instance { get; } = new();

    public IArchivePromptService Prompts { get; } = new WinFormsArchivePromptService();
    public IArchiveWorkspaceHost Workspace { get; } = new WinFormsArchiveWorkspaceHost();
    public IArchiveDisplaySink Display { get; } = new WinFormsArchiveDisplaySink();
    public IRaycastProvider Raycast { get; } = new WinFormsRaycastProvider();
    public IUndoTransactionHost Undo { get; } = new WinFormsUndoTransactionHost();
    public IResourcePathProvider Resources { get; } = new WinFormsResourcePathProvider();

    internal sealed class WinFormsArchivePromptService(
        Func<IWin32Window> preferredOwnerProvider = null,
        Func<IWin32Window, IWin32Window> ownerResolver = null) : IArchivePromptService
    {
        private IWin32Window ResolveOwner(IWin32Window preferredOwner) =>
            ownerResolver != null
                ? ownerResolver(preferredOwner)
                : ModalOwnerResolver.Resolve(preferredOwner);

        public void ShowMessage(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.None)
        {
            var mainForm = preferredOwnerProvider != null ? null : Program.MainForm;
            var preferredOwner = preferredOwnerProvider != null ? preferredOwnerProvider() : mainForm;
            void Show()
            {
                var resolvedOwner = ResolveOwner(preferredOwner);
                if (title == null && icon == ArchivePromptIcon.None)
                    MessageBox.Show(resolvedOwner, message);
                else
                    MessageBox.Show(resolvedOwner, message, title ?? string.Empty, MessageBoxButtons.OK, ToMessageBoxIcon(icon));
            }

            if (mainForm != null)
                UiThreadMarshaler.Invoke(mainForm, Show);
            else
                Show();
        }

        public bool Confirm(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.Question)
        {
            var mainForm = preferredOwnerProvider != null ? null : Program.MainForm;
            var preferredOwner = preferredOwnerProvider != null ? preferredOwnerProvider() : mainForm;
            bool Show() => MessageBox.Show(
                ResolveOwner(preferredOwner),
                message,
                title ?? string.Empty,
                MessageBoxButtons.YesNo,
                ToMessageBoxIcon(icon)) == DialogResult.Yes;

            return mainForm != null
                ? UiThreadMarshaler.InvokeOrDefault(mainForm, Show)
                : Show();
        }

        public ArchiveHeaderEditResult? PromptEditArchiveHeader(
            Platform currentPlatform,
            GameVersion currentGame,
            int currentCreatedDate,
            string currentCreatedDateString)
        {
            ArchiveHeaderEditResult? Show()
            {
                var pack = NewArchive.GetExistingArchive(
                    currentPlatform,
                    currentGame,
                    currentCreatedDate,
                    currentCreatedDateString);

                if (!pack.HasValue)
                    return null;

                return new ArchiveHeaderEditResult(
                    pack.Value.newPlatform,
                    pack.Value.newGame,
                    pack.Value.fileDate,
                    pack.Value.dateString);
            }

            var mainForm = Program.MainForm;
            return mainForm != null
                ? UiThreadMarshaler.InvokeOrDefault(mainForm, Show)
                : Show();
        }

        public byte[] PromptChangeRenderWareVersion(
            string assetName,
            byte[] data,
            ref RWVersion? targetVersion,
            ref bool rememberForAll)
        {
            var mainForm = Program.MainForm;
            if (mainForm == null)
                return ChangeRWVersion.ChangeVersion(assetName, data, ref targetVersion, ref rememberForAll);

            RWVersion? localTargetVersion = targetVersion;
            bool localRememberForAll = rememberForAll;
            bool executed = false;

            byte[] result = UiThreadMarshaler.InvokeOrDefault(
                mainForm,
                () =>
                {
                    executed = true;
                    return ChangeRWVersion.ChangeVersion(assetName, data, ref localTargetVersion, ref localRememberForAll);
                },
                defaultValue: data);

            if (executed)
            {
                targetVersion = localTargetVersion;
                rememberForAll = localRememberForAll;
                return result;
            }

            return data;
        }

        private static MessageBoxIcon ToMessageBoxIcon(ArchivePromptIcon icon) => icon switch
        {
            ArchivePromptIcon.Information => MessageBoxIcon.Information,
            ArchivePromptIcon.Warning => MessageBoxIcon.Warning,
            ArchivePromptIcon.Error => MessageBoxIcon.Error,
            ArchivePromptIcon.Question => MessageBoxIcon.Question,
            _ => MessageBoxIcon.None
        };
    }

    private sealed class WinFormsArchiveWorkspaceHost : IArchiveWorkspaceHost
    {
        public IEnumerable<Archive> OpenArchives =>
            Program.ArchiveEditors?
                .Where(ae => ae?.archive != null)
                .Select(ae => ae.archive)
            ?? Array.Empty<Archive>();

        public Archive FindArchiveContainingAsset(uint assetID) =>
            Program.ArchiveManager?.ArchiveEditorContainingAsset(assetID)?.archive;

        public Archive FindArchiveContainingAsset(Asset asset) =>
            Program.ArchiveManager?.ArchiveEditorContainingAsset(asset)?.archive;

        public void CloseAssetEditor(Asset asset)
        {
            if (Program.MainForm != null && Program.MainForm.InvokeRequired)
                UiThreadMarshaler.Post(Program.MainForm, () => Program.EditorManager?.CloseEditor(asset));
            else
                Program.EditorManager?.CloseEditor(asset);
        }

        public void CloseAssetEditor(AssetHost host)
        {
            if (Program.MainForm != null && Program.MainForm.InvokeRequired)
                UiThreadMarshaler.Post(Program.MainForm, () => Program.EditorManager?.CloseEditor(host));
            else
                Program.EditorManager?.CloseEditor(host);
        }

        public void RegisterArchiveSubscriptions(Archive archive) =>
            Program.NameRepository?.RegisterSubscriptions(archive);

        public void UnregisterArchiveSubscriptions(Archive archive) =>
            Program.NameRepository?.UnregisterSubscriptions(archive);
    }

    private sealed class WinFormsArchiveDisplaySink : IArchiveDisplaySink
    {
        public void BeginTextureUpdates() =>
            Program.TextureManager?.BeginTextureUpdates();

        public void EndTextureUpdates() =>
            Program.TextureManager?.EndTextureUpdates();

        public void AddTextureMipmaps(
            string textureName,
            TextureNativeStruct_0001 textureNativeStruct,
            int width,
            int height,
            byte[][] mipmaps) =>
            Program.TextureManager?.AddTextureMipmaps(textureName, textureNativeStruct, width, height, mipmaps);

        public void AddToJspNodeInfos(uint jspAssetID, xJSPNodeInfo[] nodeInfo) =>
            Program.Renderer?.Assets.AddToJspNodeInfos(jspAssetID, nodeInfo);

        public void RegisterArchiveSubscriptions(Archive archive) =>
            Program.Renderer?.Assets.RegisterSubscriptions(archive);

        public void UnregisterArchiveSubscriptions(Archive archive) =>
            Program.Renderer?.Assets.UnregisterSubscriptions(archive);
    }

    private sealed class WinFormsRaycastProvider : IRaycastProvider
    {
        public Vector3 GetRayIntersectionPosition(Ray ray, uint ignoreAssetID)
        {
            var renderer = Program.Renderer;
            if (renderer == null)
                return ray.Position;

            return renderer.Assets.GetRayIntersectionPosition(renderer, ray, ignoreAssetID);
        }
    }

    private sealed class WinFormsUndoTransactionHost : IUndoTransactionHost
    {
        public object GetTransactionOwner(Asset asset) =>
            Program.ArchiveManager?.ArchiveEditorContainingAsset(asset);

        public object GetTransactionOwner(AssetHost host) =>
            Program.ArchiveManager?.ArchiveEditorContainingAsset(host);

        public object GetTransactionOwner(Archive archive) =>
            archive == null
                ? null
                : Program.ArchiveManager?.ArchiveEditors.FirstOrDefault(ae => ae != null && ae.IsSameArchive(archive));

        public void BeginTransaction(object owner)
        {
            if (owner is ArchiveEditor ae)
                ae.BeginTransaction();
        }

        public void EndTransaction(object owner)
        {
            if (owner is ArchiveEditor ae)
                ae.EndTransaction();
        }

        public IDisposable BeginMultiArchiveTransactionScope(IEnumerable<object> owners)
        {
            if (owners == null || Program.UndoBuffer == null)
                return null;

            var editors = new List<ArchiveEditor>();
            foreach (var owner in owners)
            {
                if (owner is ArchiveEditor ae && !editors.Contains(ae))
                    editors.Add(ae);
            }

            return editors.Count > 0 ? Program.UndoBuffer.BeginTransactionScope(editors) : null;
        }

        public void AddActionToTransaction(object owner, IReversibleAction action)
        {
            if (owner is ArchiveEditor ae)
                Program.UndoBuffer?.AddActionToTransaction(ae, action);
        }
    }

    private sealed class WinFormsResourcePathProvider : IResourcePathProvider
    {
        public string ResourcesFolder => Program.ResourcesFolder;
    }
}
