using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.Gizmos;
using IndustrialPark.Properties;
using Newtonsoft.Json;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using EvilAssetId = EvilHop.Common.AssetId;
using EvilCameraAsset = EvilHop.Assets.CameraAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;
using EvilFogAsset = EvilHop.Assets.FogAsset;
using EvilGroupAsset = EvilHop.Assets.GroupAsset;
using EvilMovePointAsset = EvilHop.Assets.MovePointAsset;
using EvilScriptAsset = EvilHop.Assets.ScriptAsset;
using EvilSoundFXAsset = EvilHop.Assets.SoundFXAsset;
using EvilVolumeAsset = EvilHop.Assets.VolumeAsset;
using EvilWireframeAsset = EvilHop.Assets.WireframeAsset;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialPark.ArchiveEditors;

public partial class InternalAssetEditor : InternalEditor
{
    private readonly AsyncOperationRunner operationRunner = new();
    private readonly AsyncProgressCoordinator progressCoordinator;

    public InternalAssetEditor(Asset asset, ArchiveEditor archive)
        : this(ResolveAssetHost(asset, archive), archive)
    {
    }

    public InternalAssetEditor(AssetHost assetHost, ArchiveEditor archive) : base(assetHost, archive)
    {
        InitializeComponent();
        progressCoordinator = WinFormsAsyncProgress.CreateCoordinator(this, operationRunner);

        SetAsset(assetHost);

        if (CanSetupCam(assetHost))
            SetupForCam();
        else if (asset is AssetCSN)
            SetupForCsn();
        else if (CanSetupAddSelected(assetHost))
            SetupForAddSelected();
        else if (CanSetupScrp(assetHost))
            SetupForScrp();
        else if (CanSetupWire(assetHost))
            SetupForWire();
        else if (CanSetupFog(assetHost))
            SetupForFog();
        else if (asset is AssetJSP_INFO)
            SetupForJSPInfo();

        if (CanSetupCopyPasteTransformation(assetHost))
            SetupForCopyPasteTransformation();

        if (CanSetupBakeScaleRot(assetHost))
            SetupForBakeScaleRot();

        AddRow();

        AddTool("Find who targets me", (_, _) => Program.EditorManager.OpenWhoTargetsAssetEditors(GetAssetID()));
        AddTool("Open wiki page", (_, _) => OpenWikiPage());

        for (int i = 1; i < tableLayoutPanel1.RowCount; i++)
        {
            var rs = new RowStyle(SizeType.Absolute, RowSizes[i]);
            if (i < tableLayoutPanel1.RowStyles.Count)
                tableLayoutPanel1.RowStyles[i] = rs;
            else
                tableLayoutPanel1.RowStyles.Add(rs);
        }

        SelectFirstProperty(propertyGridAsset.SelectedGridItem);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!e.Cancel)
        {
            progressCoordinator.Cancel();
            progressCoordinator.Dispose();
            operationRunner.Cancel();
            operationRunner.Dispose();
        }
    }

    protected override void OnAssetReplaced()
    {
        object editableTarget = (object)assetHost.EvilHopAsset ?? asset;
        if (propertyGridAsset is AssetReferencePropertyGrid refGrid)
            refGrid.LinkContextProvider = new HostLinkContextProvider(assetHost);
        propertyGridAsset.SelectedObject = editableTarget != null ? DynamicTypeDescriptor.Create(editableTarget) : null;
        viewToolStripMenuItem.Visible = CanViewAssetHost(assetHost);
    }

    internal static bool CanSetupCam(AssetHost host) =>
        host?.LegacyAsset is AssetCAM || host?.EvilHopAsset is EvilCameraAsset;

    internal static bool CanSetupAddSelected(AssetHost host) =>
        host?.LegacyAsset is IAssetAddSelected || host?.EvilHopAsset is EvilGroupAsset;

    internal static bool CanSetupScrp(AssetHost host) =>
        host?.LegacyAsset is AssetSCRP || host?.EvilHopAsset is EvilScriptAsset;

    internal static bool CanSetupWire(AssetHost host) =>
        host?.LegacyAsset is AssetWIRE || host?.EvilHopAsset is EvilWireframeAsset;

    internal static bool CanSetupFog(AssetHost host) =>
        host?.LegacyAsset is AssetFOG || host?.EvilHopAsset is EvilFogAsset;

    internal static bool CanSetupCopyPasteTransformation(AssetHost host)
    {
        if (host == null)
            return false;

        if (host.LegacyAsset != null)
            return host.LegacyAsset is IAssetCopyPasteTransformation;

        if (host.EvilHopAsset is EvilCameraAsset or EvilVolumeAsset or EvilHop.Assets.DashTrackAsset or EvilHop.Assets.GrassMeshAsset or EvilHop.Assets.NavigationMeshAsset)
            return false;

        return DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host) != null;
    }

    internal static bool CanSetupBakeScaleRot(AssetHost host)
    {
        if (host == null)
            return false;

        bool isEntity = host.LegacyAsset is EntityAsset || host.EvilHopAsset is EvilEntityAsset;
        if (!isEntity)
            return false;

        return host.AssetType is not (
            AssetType.Trigger or
            AssetType.Pickup or
            AssetType.Player or
            AssetType.UI or
            AssetType.UIFont);
    }

    internal static bool ApplyCameraViewPosition(AssetHost host, Vector3 position)
    {
        if (host?.LegacyAsset is AssetCAM legacyCam)
        {
            legacyCam.SetPosition(position);
            legacyCam.InvokePropertyChanged(true);
            return true;
        }

        if (host?.EvilHopAsset is EvilCameraAsset evilCam)
        {
            evilCam.Position = new NumVector3(position.X, position.Y, position.Z);
            host.NotifyAssetChanged(true);
            return true;
        }

        return false;
    }

    internal static bool ApplyCameraViewDirection(AssetHost host, Vector3 forward, Vector3 up, Vector3 right)
    {
        if (host?.LegacyAsset is AssetCAM legacyCam)
        {
            legacyCam.SetNormalizedForward(forward);
            legacyCam.SetNormalizedUp(up);
            legacyCam.SetNormalizedLeft(right);
            legacyCam.InvokePropertyChanged(true);
            return true;
        }

        if (host?.EvilHopAsset is EvilCameraAsset evilCam)
        {
            evilCam.Forward = new NumVector3(forward.X, forward.Y, forward.Z);
            evilCam.Up = new NumVector3(up.X, up.Y, up.Z);
            evilCam.Left = new NumVector3(-right.X, -right.Y, -right.Z);
            host.NotifyAssetChanged(true);
            return true;
        }

        return false;
    }

    internal static string GetAddSelectedItemsText(AssetHost host)
    {
        if (host?.LegacyAsset is IAssetAddSelected legacy)
            return legacy.GetItemsText;

        if (host?.EvilHopAsset is EvilGroupAsset)
            return "group";

        return "items";
    }

    internal static List<uint> GetAddSelectedItems(AssetHost host)
    {
        if (host?.LegacyAsset is IAssetAddSelected legacy)
            return legacy.GetItems();

        if (host?.EvilHopAsset is EvilGroupAsset group)
            return group.Items.Select(id => id.Value).Where(id => id != 0).ToList();

        return [];
    }

    internal static bool AddSelectedItemsToHost(AssetHost host, IEnumerable<uint> selectedIds)
    {
        if (host?.LegacyAsset is IAssetAddSelected legacy)
        {
            legacy.AddItems([.. selectedIds]);
            ((Asset)legacy).InvokePropertyChanged(true);
            return true;
        }

        if (host?.EvilHopAsset is EvilGroupAsset group)
        {
            var existing = new HashSet<uint>(group.Items.Select(id => id.Value));
            foreach (uint id in selectedIds)
            {
                if (existing.Add(id))
                    group.Items.Add(new EvilAssetId(id));
            }
            host.NotifyAssetChanged(true);
            return true;
        }

        return false;
    }

    internal static List<Asset> ConvertScriptHostToGroupOfTimers(AssetHost host, Platform platform, Func<uint, bool> exists)
    {
        if (host?.LegacyAsset is AssetSCRP legacyScript)
            return AssetFactory.ConvertScriptToGroupOfTimers(platform, legacyScript, exists);

        if (host?.EvilHopAsset is not EvilScriptAsset evilScript)
            return [];

        bool isBigEndian = host.Platform.Endianness() == Endianness.Big;
        LinkType linkType = host.Game >= GameVersion.ROTU ? LinkType.TimedRotu : LinkType.Timed;
        Link[] timedLinks = LinkListEditor.ToIndustrialParkScriptLinks(evilScript.Events, host.Game, linkType, isBigEndian);
        Link[] normalLinks = LinkListEditor.ToIndustrialParkLinks(evilScript.Links, host.Game, LinkType.Normal, isBigEndian);

        var assets = new List<Asset>();
        int num = 1;
        foreach (Link link in timedLinks)
        {
            var timer = (AssetTIMR)AssetFactory.GenerateTemplate(host.Game, platform, exists, AssetTemplate.Timer, $"{host.AssetName}_TIMER_{num:D2}", ignoreNumber: true)[0];
            timer.Time = link.Time;
            timer.Links = [
                new Link(timer.game)
                {
                    EventReceiveID = (ushort)EventBFBB.Expired,
                    EventSendID = link.EventSendID,
                    TargetAsset = link.TargetAsset,
                    ArgumentAsset = link.ArgumentAsset,
                    Parameter1 = link.Parameter1,
                    Parameter2 = link.Parameter2,
                    Parameter3 = link.Parameter3,
                    Parameter4 = link.Parameter4,
                }
            ];
            assets.Add(timer);
            num++;
        }

        var group = (AssetGRUP)AssetFactory.GenerateTemplate(host.Game, platform, exists, AssetTemplate.Group, $"{host.AssetName}_GROUP", ignoreNumber: true)[0];
        group.Items = assets.Select(a => new AssetID(a.assetID)).ToArray();
        group.Links = normalLinks;
        assets.Insert(0, group);
        return assets;
    }

    internal static void ExportWireframeToObj(AssetHost host, string filePath)
    {
        if (host?.LegacyAsset is AssetWIRE legacyWire)
        {
            legacyWire.ToObj(filePath);
            return;
        }

        if (host?.EvilHopAsset is not EvilWireframeAsset evilWire)
            return;

        using var objFile = new StreamWriter(new FileStream(filePath, FileMode.Create));
        objFile.WriteLine("# Created by Industrial Park");
        objFile.WriteLine();
        foreach (var v in evilWire.Vertices)
            objFile.WriteLine($"v {v.X} {v.Y} {v.Z}");
        objFile.WriteLine();
        objFile.WriteLine("o wireframe_01");
        foreach (var l in evilWire.Lines)
            objFile.WriteLine($"l {l.Start + 1} {l.End + 1}");
    }

    internal static void ImportWireframeFromObj(AssetHost host, string filePath)
    {
        if (host?.LegacyAsset is AssetWIRE legacyWire)
        {
            legacyWire.FromObj(filePath);
            return;
        }

        if (host?.EvilHopAsset is not EvilWireframeAsset evilWire)
            return;

        static EvilWireframeAsset.Line FromFace(IList<string> face, int v0, int v1) => new(
            (ushort)(Convert.ToUInt16(face[v0].Split('/')[0]) - 1),
            (ushort)(Convert.ToUInt16(face[v1].Split('/')[0]) - 1));

        static EvilWireframeAsset.Line FromSpline(IList<string> face, int v0, int v1) => new(
            (ushort)(Convert.ToUInt16(face[v0]) - 1),
            (ushort)(Convert.ToUInt16(face[v1]) - 1));

        var vertices = new List<NumVector3>();
        var lines = new List<EvilWireframeAsset.Line>();
        string[] objFile = File.ReadAllLines(filePath);
        foreach (var s in objFile)
        {
            if (s.StartsWith("v "))
            {
                string[] a = Regex.Replace(s, @"\s+", " ").Split(' ');
                vertices.Add(new NumVector3(Convert.ToSingle(a[1]), Convert.ToSingle(a[2]), Convert.ToSingle(a[3])));
            }
            else if (s.StartsWith("f "))
            {
                var a = s.Split(' ').ToList();
                if (a.Last() == "")
                    a.RemoveAt(a.Count - 1);

                for (int i = 1; i < a.Count; i++)
                    for (int j = 1; j < a.Count; j++)
                        if (i < j)
                            lines.Add(FromFace(a, i, j));
            }
            else if (s.StartsWith("l "))
            {
                var a = s.Split(' ').ToList();
                if (a.Last() == "")
                    a.RemoveAt(a.Count - 1);

                for (int i = 1; i < a.Count - 1; i++)
                    lines.Add(FromSpline(a, i, i + 1));
            }
        }

        evilWire.Vertices.Clear();
        foreach (var vertex in vertices)
            evilWire.Vertices.Add(vertex);

        evilWire.Lines.Clear();
        foreach (var line in lines)
            evilWire.Lines.Add(line);
    }

    internal static AssetTransformation GetHostTransformation(AssetHost host)
    {
        if (host == null)
            return null;

        if (host.LegacyAsset is IAssetCopyPasteTransformation legacy)
            return legacy.GetTransformation();

        var adapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host);
        if (adapter == null)
            return null;

        var pos = adapter.Position;
        var transformation = new AssetTransformation
        {
            _positionX = pos.X,
            _positionY = pos.Y,
            _positionZ = pos.Z,
        };

        if (adapter.CanRotate)
        {
            var eulerDeg = adapter.RotationEulerDegrees;
            transformation._yaw = MathUtil.DegreesToRadians(eulerDeg.X);
            transformation._pitch = MathUtil.DegreesToRadians(eulerDeg.Y);
            transformation._roll = MathUtil.DegreesToRadians(eulerDeg.Z);
        }

        if (host.EvilHopAsset is EvilSoundFXAsset sfx)
        {
            transformation._scaleSfxMin = sfx.InnerRadius;
            transformation._scaleSfxMax = sfx.OuterRadius;
        }
        else if (host.EvilHopAsset is EvilMovePointAsset mvpt)
        {
            transformation._scaleSingle = mvpt.ArenaRadius;
        }
        else if (adapter.CanScale)
        {
            var scale = adapter.Scale;
            transformation._scaleX = scale.X;
            transformation._scaleY = scale.Y;
            transformation._scaleZ = scale.Z;
        }

        return transformation;
    }

    internal static bool SetHostTransformation(AssetHost host, AssetTransformation transformation)
    {
        if (host == null || transformation == null)
            return false;

        if (host.LegacyAsset is IAssetCopyPasteTransformation legacy)
        {
            legacy.SetTransformation(transformation);
            ((Asset)legacy).InvokePropertyChanged(true);
            return true;
        }

        var adapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host);
        if (adapter == null)
            return false;

        adapter.Position = new Vector3(transformation._positionX, transformation._positionY, transformation._positionZ);

        if (adapter.CanRotate)
        {
            adapter.RotationEulerDegrees = new Vector3(
                MathUtil.RadiansToDegrees(transformation._yaw),
                MathUtil.RadiansToDegrees(transformation._pitch),
                MathUtil.RadiansToDegrees(transformation._roll));
        }

        if (host.EvilHopAsset is EvilSoundFXAsset sfx)
        {
            sfx.InnerRadius = transformation._scaleSfxMin;
            sfx.OuterRadius = transformation._scaleSfxMax;
        }
        else if (host.EvilHopAsset is EvilMovePointAsset mvpt)
        {
            mvpt.ArenaRadius = transformation._scaleSingle;
        }
        else if (adapter.CanScale && host.AssetType != AssetType.Player && host.AssetType != AssetType.Pickup)
        {
            adapter.Scale = new Vector3(transformation._scaleX, transformation._scaleY, transformation._scaleZ);
        }

        host.NotifyAssetChanged(true);
        return true;
    }

    internal static bool ApplyHostBakeRotation(AssetHost host, IArchiveHost archiveHost = null)
    {
        if (host?.LegacyAsset is EntityAsset legacyEntity)
        {
            legacyEntity.ApplyBakeRotation();
            legacyEntity.InvokePropertyChanged(true);
            return true;
        }

        if (host?.EvilHopAsset is EvilEntityAsset evilEntity)
        {
            uint currentModel = evilEntity.Physical.ModelId.Value;
            uint newValue = ArchiveModelTransformer.ApplyBakeRotation(
                currentModel,
                evilEntity.Angle.X,
                evilEntity.Angle.Y,
                evilEntity.Angle.Z,
                archiveHost);
            if (newValue != currentModel)
            {
                evilEntity.Physical.ModelId = new EvilAssetId(newValue);
                evilEntity.Angle = NumVector3.Zero;
            }
            host.NotifyAssetChanged(true);
            return true;
        }

        return false;
    }

    internal static bool ApplyHostBakeScale(AssetHost host, IArchiveHost archiveHost = null)
    {
        if (host?.LegacyAsset is EntityAsset legacyEntity)
        {
            legacyEntity.ApplyBakeScale();
            legacyEntity.InvokePropertyChanged(true);
            return true;
        }

        if (host?.EvilHopAsset is EvilEntityAsset evilEntity)
        {
            uint currentModel = evilEntity.Physical.ModelId.Value;
            uint newValue = ArchiveModelTransformer.ApplyBakeScale(
                host.AssetName,
                currentModel,
                new Vector3(evilEntity.Scale.X, evilEntity.Scale.Y, evilEntity.Scale.Z),
                archiveHost);
            if (newValue != currentModel)
            {
                evilEntity.Physical.ModelId = new EvilAssetId(newValue);
                evilEntity.Scale = NumVector3.One;
            }
            host.NotifyAssetChanged(true);
            return true;
        }

        return false;
    }

    internal static bool TryCreateFogPreviewState(AssetHost host, out SceneFogState state)
    {
        if (host?.EvilHopAsset is EvilFogAsset evilFog)
        {
            state = EvilHopFogSceneDescriptor.CreateState(host.AssetID, evilFog);
            return true;
        }

        state = default;
        return false;
    }

    public override void RefreshPropertyGrid()
    {
        if (IsDisposed || Disposing || !IsHandleCreated)
            return;

        if (InvokeRequired)
            Invoke(propertyGridAsset.Refresh);
        else
            propertyGridAsset.Refresh();
    }

    private void propertyGridAsset_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
    {
        if (asset != null)
            asset.InvokePropertyChanged(true);
        else
            assetHost.NotifyAssetChanged(true);

        Program.MainForm?.gizmoManager?.InvalidatePlacementCache();
    }

    internal static ILinkContextProvider CreateLinkContextProvider(AssetHost host) =>
        new HostLinkContextProvider(host);

    private readonly List<int> RowSizes = new List<int>() { -1 };
    private const int ButtonSize = 28;

    private int AddRow()
    {
        if (!EnableAssetToolButtons)
            return -1;
        tableLayoutPanel1.RowCount += 1;
        RowSizes.Add(ButtonSize);
        return tableLayoutPanel1.RowCount - 1;
    }

    private (Button button, ToolStripMenuItem menuItem) AddTool(string text, EventHandler click, bool doubleSpan = false)
    {
        Button button = null;
        if (EnableAssetToolButtons)
        {
            button = new Button() { Dock = DockStyle.Fill, Text = text, AutoSize = true };
            button.Click += click;
            tableLayoutPanel1.Controls.Add(button);
            if (doubleSpan)
                tableLayoutPanel1.SetColumnSpan(button, 2);
        }

        var menuItem = new ToolStripMenuItem(text);
        menuItem.Click += click;
        this.toolsToolStripMenuItem.DropDownItems.Add(menuItem);

        return (button, menuItem);
    }

    private void SetupForJSPInfo()
    {
        AddRow();
        AddTool("Generate JSPInfo", async (s, e) =>
        {
            if (progressCoordinator.IsRunning)
                return;

            var currentAsset = GetCurrentAsset<AssetJSP_INFO>();
            var game = archiveEditor.archive.Game;
            var platform = archiveEditor.archive.Platform;
            var jsps = archiveEditor.archive.Assets.OfType<AssetJSP>().Where(a => currentAsset.JSP_AssetIDs.Contains(a.assetID)).ToList();

            await progressCoordinator.RunAsync(
                "Generating JSPInfo",
                (_, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    JSPService.GenerateJSPInfo(game, platform, currentAsset, jsps);
                    return Task.CompletedTask;
                },
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate("Generating JSPInfo..."),
                onSuccess: () => currentAsset.InvokePropertyChanged(true),
                onError: ex => MessageBox.Show($"Unable to generate JSPInfo: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        });
    }

    private void SetupForCam()
    {
        AddRow();

        AddTool("Get View Position", (_, _) =>
        {
            ApplyCameraViewPosition(assetHost, Program.Renderer.Camera.Position);
        });

        AddTool("Get View Direction", (_, _) =>
        {
            var cam = Program.Renderer.Camera;
            ApplyCameraViewDirection(assetHost, cam.Forward, cam.Up, cam.Right);
        });
    }

    private void SetupForAddSelected()
    {
        AddRow();
        string itemsText = GetAddSelectedItemsText(assetHost);
        AddTool($"Select {itemsText} assets", (_, _) =>
        {
            Program.ArchiveManager.SetSelectedAssets(GetAddSelectedItems(assetHost), false);
        });
        AddTool($"Add selected to {itemsText}", (_, _) =>
        {
            AddSelectedItemsToHost(assetHost, archiveEditor.SelectedAssetIDs);
        });
    }

    private void SetupForFog()
    {
        AddRow();
        AddTool("Preview Fog", (_, _) =>
        {
            if (asset is AssetFOG legacyFog)
                Program.Renderer.Fog = legacyFog;
            else if (TryCreateFogPreviewState(assetHost, out var fogState))
                Program.Renderer.ActiveFogState = fogState;
        }, true);
    }

    private void SetupForScrp()
    {
        AddRow();
        AddTool("Convert to group of timers", (_, _) =>
        {
            var newAssets = ConvertScriptHostToGroupOfTimers(assetHost, archiveEditor.archive.Platform, archiveEditor.archive.ContainsAsset);

            using (archiveEditor.BeginTransactionScope())
            {
                var layer = archiveEditor.archive.GetOrCreateLayerOfType(LayerType.Default);
                archiveEditor.archive.AddMultipleAssets(newAssets, layer, false);
            }

            Program.ArchiveManager.SetSelectedAssets(newAssets);
        }, true);
    }

    private void SetupForCsn()
    {
        AddRow();
        AddTool("Export All", async (_, _) =>
        {
            if (progressCoordinator.IsRunning)
                return;

            using var openFolder = new FolderBrowserDialog();
            if (openFolder.ShowDialog() != DialogResult.OK)
                return;

            var currentAsset = GetCurrentAsset<AssetCSN>();
            string targetFolder = openFolder.SelectedPath;
            var endianness = archiveEditor.archive.Platform.Endianness();

            await progressCoordinator.RunAsync(
                "Exporting Cutscene",
                (_, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    currentAsset.ExtractToFolder(targetFolder, endianness);
                    return Task.CompletedTask;
                },
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Exporting {currentAsset.assetName}..."),
                onError: ex => MessageBox.Show($"Unable to export cutscene: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        }, true);
    }

    private void SetupForWire()
    {
        AddRow();

        AddTool("Import", async (_, _) =>
        {
            if (progressCoordinator.IsRunning)
                return;

            using OpenFileDialog openFile = new OpenFileDialog
            {
                Filter = "OBJ Files|*.obj|All files|*.*",
            };

            if (openFile.ShowDialog() != DialogResult.OK)
                return;

            var currentHost = assetHost;
            string filePath = openFile.FileName;

            await progressCoordinator.RunAsync(
                "Importing Wireframe OBJ",
                (_, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    ImportWireframeFromObj(currentHost, filePath);
                    return Task.CompletedTask;
                },
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Importing {Path.GetFileName(filePath)}..."),
                onSuccess: () =>
                {
                    if (currentHost.LegacyAsset != null)
                        currentHost.LegacyAsset.InvokePropertyChanged(true);
                    else
                        currentHost.NotifyAssetChanged(true);
                },
                onError: ex => MessageBox.Show($"Unable to import OBJ: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        });

        AddTool("Export", async (_, _) =>
        {
            if (progressCoordinator.IsRunning)
                return;

            var currentHost = assetHost;
            using SaveFileDialog saveFile = new SaveFileDialog()
            {
                Filter = "OBJ Files|*.obj|All files|*.*",
                FileName = currentHost.AssetName
            };

            if (saveFile.ShowDialog() != DialogResult.OK)
                return;

            string filePath = saveFile.FileName;
            await progressCoordinator.RunAsync(
                "Exporting Wireframe OBJ",
                (_, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    ExportWireframeToObj(currentHost, filePath);
                    return Task.CompletedTask;
                },
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Exporting {currentHost.AssetName}..."),
                onError: ex => MessageBox.Show($"Unable to export OBJ: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        });
    }

    private void SetupForCopyPasteTransformation()
    {
        AddRow();

        AddTool("Copy Transformation", (_, _) =>
        {
            if (GetHostTransformation(assetHost) is AssetTransformation transformation)
            {
                try
                {
                    Clipboard.SetText(JsonConvert.SerializeObject(transformation));
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Unable to copy transformation to clipboard: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        });

        AddTool("Paste Transformation", (_, _) =>
        {
            AssetTransformation transformation;
            try
            {
                transformation = JsonConvert.DeserializeObject<AssetTransformation>(Clipboard.GetText()) ?? throw new Exception("no transformation found");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"There was an error pasting the transformation from clipboard: ${ex.Message}. Are you sure you have a transformation copied?");
                return;
            }
            SetHostTransformation(assetHost, transformation);
        });
    }

    internal static IWin32Window ResolveToolTipTarget(Button button, ToolStripMenuItem menuItem, IWin32Window fallbackWindow) =>
        (IWin32Window)button ?? menuItem?.GetCurrentParent() ?? menuItem?.Owner ?? fallbackWindow;

    private void SetupForBakeScaleRot()
    {
        AddRow();

        components ??= new System.ComponentModel.Container();
        var toolTip = new ToolTip(components);
        (var button, var menuItem) = AddTool("Bake Rotation", (_, _) =>
        {
            var result = MessageBox.Show(Resources.BakeRotationDescription, "Bake Rotation", MessageBoxButtons.OKCancel);
            if (result == DialogResult.OK)
                ApplyHostBakeRotation(assetHost);
        });
        var bakeRotationButton = button;
        var bakeRotationMenuItem = menuItem;
        if (bakeRotationButton != null)
            bakeRotationButton.MouseHover += (_, _) => toolTip.Show(Resources.BakeRotationDescription, bakeRotationButton);
        if (bakeRotationMenuItem != null)
            bakeRotationMenuItem.MouseHover += (_, _) =>
            {
                var target = ResolveToolTipTarget(bakeRotationButton, bakeRotationMenuItem, this);
                if (target != null)
                    toolTip.Show(Resources.BakeRotationDescription, target);
            };

        (button, menuItem) = AddTool("Bake Scale", (_, _) =>
        {
            var result = MessageBox.Show(Resources.BakeScaleDescription, "Bake Scale", MessageBoxButtons.OKCancel);
            if (result == DialogResult.OK)
                ApplyHostBakeScale(assetHost);
        });
        var bakeScaleButton = button;
        var bakeScaleMenuItem = menuItem;
        if (bakeScaleButton != null)
            bakeScaleButton.MouseHover += (_, _) => toolTip.Show(Resources.BakeScaleDescription, bakeScaleButton);
        if (bakeScaleMenuItem != null)
            bakeScaleMenuItem.MouseHover += (_, _) =>
            {
                var target = ResolveToolTipTarget(bakeScaleButton, bakeScaleMenuItem, this);
                if (target != null)
                    toolTip.Show(Resources.BakeScaleDescription, target);
            };
    }

    private T GetCurrentAsset<T>() where T : Asset => (T)asset;
}
