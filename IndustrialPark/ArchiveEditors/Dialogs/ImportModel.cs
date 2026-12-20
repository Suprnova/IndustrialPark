using IndustrialPark.Archives;
using IndustrialPark.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using static IndustrialPark.Models.Assimp_IO;

namespace IndustrialPark.ArchiveEditors;

public partial class ImportModel : Form
{
    public static async Task<ImportModelResult> GetImportDataAsync(
        GameVersion game,
        Platform platform,
        IWin32Window owner = null,
        CancellationToken cancellationToken = default,
        Func<bool> canShowUi = null)
    {
        if (!CanShowPostAwaitUi(owner, cancellationToken, canShowUi))
            return null;

        using ImportModel a = new ImportModel(game, platform, null);
        if (a.ShowDialog(owner) != DialogResult.OK || a.filePaths == null || !a.filePaths.Any())
            return null;

        List<string> filePaths = [.. a.filePaths];
        AssetType assetType = a.assetType;
        ImportModelSettings settings = a.GetImportModelSettings();
        bool splitClump = a.checkBoxSplitClump.Checked;
        bool overwrite = a.checkBoxOverwrite.Checked;
        bool generateSimps = a.checkBoxGenSimps.Checked;
        bool ledgeGrabSimps = a.checkBoxLedgeGrab.Checked;
        bool piptVColors = a.checkBoxCreatePIPT.Checked;
        bool visibleSimps = a.checkBoxVisibleSimps.Checked;
        bool solidSimps = a.checkBoxSolidSimps.Checked;

        using var coordinator = WinFormsAsyncProgress.CreateDialogCoordinator(owner);

        return await RunBatchModelImportAsync(
            coordinator,
            (progress, ct, errors) => ImportModelCoordinator.BuildBatchModelCollectionsAsync(
                game,
                platform,
                assetType,
                filePaths,
                settings,
                splitClump,
                errors,
                progress,
                ct),
            filePaths.Count,
            assetType,
            overwrite,
            generateSimps,
            ledgeGrabSimps,
            piptVColors,
            visibleSimps,
            solidSimps,
            owner,
            cancellationToken,
            canShowUi);
    }

    public static async Task<byte[]> GetSingleModelAsync(
        GameVersion game,
        Platform platform,
        AssetType assetType,
        IWin32Window owner = null,
        CancellationToken cancellationToken = default,
        Func<bool> canShowUi = null)
    {
        if (!CanShowPostAwaitUi(owner, cancellationToken, canShowUi))
            return null;

        using ImportModel a = new ImportModel(game, platform, assetType);
        if (a.ShowDialog(owner) != DialogResult.OK || a.filePaths == null || !a.filePaths.Any())
            return null;

        string filePath = a.filePaths[0];
        ImportModelSettings settings = a.GetImportModelSettings();

        using var coordinator = WinFormsAsyncProgress.CreateDialogCoordinator(owner);

        return await RunSingleModelImportAsync(
            coordinator,
            Path.GetFileName(filePath),
            (_, ct) => ImportModelCoordinator.BuildSingleModelDataAsync(game, assetType, filePath, settings, ct),
            owner,
            cancellationToken,
            canShowUi);
    }

    internal static bool CanShowPostAwaitUi(
        IWin32Window owner,
        CancellationToken cancellationToken,
        Func<bool> canShowUi)
    {
        if (cancellationToken.IsCancellationRequested)
            return false;

        if (canShowUi != null && !canShowUi())
            return false;

        if (owner is Control ownerControl && (ownerControl.IsDisposed || ownerControl.Disposing))
            return false;

        return true;
    }

    internal static async Task<ImportModelResult> RunBatchModelImportAsync(
        AsyncProgressCoordinator coordinator,
        Func<IProgress<OperationProgress>, CancellationToken, List<string>, Task<List<List<AssetRecord>>>> importWork,
        int fileCount,
        AssetType assetType,
        bool overwrite,
        bool generateSimps,
        bool ledgeGrabSimps,
        bool piptVColors,
        bool visibleSimps,
        bool solidSimps,
        IWin32Window owner = null,
        CancellationToken cancellationToken = default,
        Func<bool> canShowUi = null,
        Action<string> showError = null)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(importWork);

        if (!CanShowPostAwaitUi(owner, cancellationToken, canShowUi))
            return null;

        showError ??= message => MessageBox.Show(
            message,
            "Error Importing Model",
            MessageBoxButtons.OK,
            MessageBoxIcon.Error);

        var errors = new List<string>();

        AsyncProgressResult<List<List<AssetRecord>>> outcome = await coordinator.RunAsync(
            "Importing Models",
            (progress, ct) => importWork(progress, ct, errors),
            cancellable: true,
            initialProgress: OperationProgress.Create(0, fileCount, "Preparing model import..."),
            cancellationToken: cancellationToken);

        if (!outcome.Succeeded || cancellationToken.IsCancellationRequested)
            return null;

        List<List<AssetRecord>> assetCollections = outcome.Value;

        if (errors.Count > 0 && CanShowPostAwaitUi(owner, cancellationToken, canShowUi))
            showError(string.Join("\n\n", errors));

        return new ImportModelResult()
        {
            AssetCollections = assetCollections,
            AssetType = assetType,
            Overwrite = overwrite,
            GenerateSimps = generateSimps,
            LedgeGrabSimps = ledgeGrabSimps,
            PiptVColors = piptVColors,
            VisibleSimps = visibleSimps,
            SolidSimps = solidSimps,
        };
    }

    internal static async Task<byte[]> RunSingleModelImportAsync(
        AsyncProgressCoordinator coordinator,
        string fileName,
        Func<IProgress<OperationProgress>, CancellationToken, Task<byte[]>> importWork,
        IWin32Window owner = null,
        CancellationToken cancellationToken = default,
        Func<bool> canShowUi = null,
        Action<string> showError = null)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(importWork);

        if (!CanShowPostAwaitUi(owner, cancellationToken, canShowUi))
            return null;

        showError ??= message => MessageBox.Show(
            message,
            "Error Importing Model",
            MessageBoxButtons.OK,
            MessageBoxIcon.Error);

        AsyncProgressResult<byte[]> outcome = await coordinator.RunAsync(
            "Importing Model",
            importWork,
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate($"Converting {fileName}..."),
            cancellationToken: cancellationToken,
            onError: ex =>
            {
                if (CanShowPostAwaitUi(owner, cancellationToken, canShowUi))
                    showError($"Model could not be imported:\n{ex.Message}");
            });

        return outcome.Succeeded && !cancellationToken.IsCancellationRequested ? outcome.Value : null;
    }

    private List<string> filePaths;
    private bool isReplacing;
    private Platform platform;
    private AssetType assetType => comboBoxAssetTypes.SelectedItem != null ? (AssetType)comboBoxAssetTypes.SelectedItem : AssetType.Model;

    public ImportModel(GameVersion game, Platform platform, AssetType? assetType)
    {
        InitializeComponent();

        buttonOK.Enabled = false;
        isReplacing = assetType != null;

        foreach (var availableType in ImportModelCoordinator.GetAvailableAssetTypes(game))
            comboBoxAssetTypes.Items.Add(availableType);

        this.platform = platform;

        comboBoxAssetTypes.SelectedItem = isReplacing ? assetType.Value : AssetType.Model;

        if (isReplacing)
        {
            Text = "Select Model";
            buttonImportRawData.Text = "Select Model...";
            comboBoxAssetTypes.Enabled = false;
        }

        filePaths = new List<string>();

        listBox1.AllowDrop = true;

        if (HasUserOptions && (!isReplacing || userAssetType == assetType))
            LoadUserOptions();
    }

    private void UpdateAvailableCheckboxes()
    {
        checkBoxFlipUVs.Enabled = true;

        (checkBoxCreatePIPT.Enabled, checkBoxCreatePIPT.Checked) =
            (platform == Platform.PlayStation2) ?
            (false, assetType == AssetType.Model && !isReplacing) :
            (assetType == AssetType.Model && !isReplacing, false);

        checkBoxOverwrite.Enabled = !isReplacing;
        if (isReplacing)
            checkBoxOverwrite.Checked = true;

        checkBoxNoMaterials.Enabled = assetType == AssetType.BSP;
        if (!checkBoxNoMaterials.Enabled)
            checkBoxNoMaterials.Checked = false;

        checkBoxSplitClump.Enabled = assetType == AssetType.JSP && !isReplacing;
        if (!checkBoxSplitClump.Enabled)
            checkBoxSplitClump.Checked = false;

        checkBoxTexCoords.Enabled = true;

        checkBoxNormals.Enabled = assetType != AssetType.JSP;
        if (assetType == AssetType.JSP)
            checkBoxNormals.Checked = false;
        if (assetType == AssetType.Model)
            checkBoxNormals.Checked = true;

        checkBoxVertexColors.Enabled = true;
        if (assetType != AssetType.Model)
            checkBoxVertexColors.Checked = true;

        checkBoxNativeData.Enabled = false;
        checkBoxNativeData.Checked = false;

        checkBoxTriStrips.Enabled = true;

        checkBoxMultiAtomic.Enabled = assetType == AssetType.Model;
        checkBoxMultiAtomic.Checked = assetType == AssetType.JSP;

        checkBoxIgnoreMeshColors.Enabled = true;
        checkBoxIgnoreMeshColors.Checked = true;

        checkBoxBinMesh.Enabled = assetType == AssetType.Model;
        checkBoxBinMesh.Checked = assetType != AssetType.BSP;

        checkBoxGeoTriangles.Enabled = assetType == AssetType.Model;
        checkBoxGeoTriangles.Checked = assetType == AssetType.Model;

        checkBoxCollTree.Enabled = assetType != AssetType.JSP;
        checkBoxCollTree.Checked = assetType != AssetType.JSP;

        UpdateSimpsBoxes();
    }

    private void UpdateSimpsBoxes()
    {
        if (isReplacing || assetType != AssetType.Model)
        {
            grpSIMP.Enabled = false;
            (checkBoxGenSimps.Enabled, checkBoxGenSimps.Checked) = (false, false);
            (checkBoxSolidSimps.Enabled, checkBoxSolidSimps.Checked) = (false, false);
            (checkBoxVisibleSimps.Enabled, checkBoxVisibleSimps.Checked) = (false, false);
            (checkBoxLedgeGrab.Enabled, checkBoxLedgeGrab.Checked) = (false, false);
        }
        else
        {
            grpSIMP.Enabled = true;
            checkBoxGenSimps.Enabled = true;
            (checkBoxSolidSimps.Enabled, checkBoxSolidSimps.Checked) = (checkBoxGenSimps.Checked, checkBoxGenSimps.Checked);
            (checkBoxVisibleSimps.Enabled, checkBoxVisibleSimps.Checked) = (checkBoxGenSimps.Checked, checkBoxGenSimps.Checked);
            (checkBoxLedgeGrab.Enabled, checkBoxLedgeGrab.Checked) = (checkBoxGenSimps.Checked, checkBoxGenSimps.Checked);
        }
    }

    internal static readonly string[] PersistedOptionNames =
    [
        nameof(checkBoxFlipUVs),
        nameof(checkBoxOverwrite),
        nameof(checkBoxSplitClump),
        nameof(checkBoxCreatePIPT),
        nameof(checkBoxNoMaterials),
        nameof(checkBoxTexCoords),
        nameof(checkBoxVertexColors),
        nameof(checkBoxTriStrips),
        nameof(checkBoxIgnoreMeshColors),
        nameof(checkBoxGeoTriangles),
        nameof(checkBoxNormals),
        nameof(checkBoxNativeData),
        nameof(checkBoxMultiAtomic),
        nameof(checkBoxBinMesh),
        nameof(checkBoxCollTree),
        nameof(checkBoxGenSimps),
        nameof(checkBoxSolidSimps),
        nameof(checkBoxVisibleSimps),
        nameof(checkBoxLedgeGrab),
    ];

    private static Dictionary<string, bool> userOptions = null;
    private static AssetType? userAssetType = null;
    private CheckBox[] controls => [
        checkBoxFlipUVs,
        checkBoxOverwrite,
        checkBoxSplitClump,
        checkBoxCreatePIPT,
        checkBoxNoMaterials,
        checkBoxTexCoords,
        checkBoxVertexColors,
        checkBoxTriStrips,
        checkBoxIgnoreMeshColors,
        checkBoxGeoTriangles,
        checkBoxNormals,
        checkBoxNativeData,
        checkBoxMultiAtomic,
        checkBoxBinMesh,
        checkBoxCollTree,
        checkBoxGenSimps,
        checkBoxSolidSimps,
        checkBoxVisibleSimps,
        checkBoxLedgeGrab,
    ];

    internal static Dictionary<string, bool> ResolveRestoredOptions(
        IReadOnlyDictionary<string, bool> savedOptions,
        IReadOnlyDictionary<string, (bool Enabled, bool DefaultChecked)> currentConstraints) =>
        ImportModelCoordinator.ResolveRestoredOptions(savedOptions, currentConstraints);

    internal static void ApplyDroppedFiles(List<string> targetFilePaths, IReadOnlyList<string> droppedFiles, bool isReplacing) =>
        ImportModelCoordinator.ApplyDroppedFiles(targetFilePaths, droppedFiles, isReplacing);

    private void SaveUserOptions()
    {
        userAssetType = assetType;
        userOptions = [];
        foreach (var control in controls)
            userOptions[control.Name] = control.Checked;
    }

    private void LoadUserOptions()
    {
        if (!isReplacing && userAssetType.HasValue && comboBoxAssetTypes.Items.Contains(userAssetType.Value))
            comboBoxAssetTypes.SelectedItem = userAssetType.Value;

        foreach (var control in controls)
        {
            if (control.Enabled && userOptions.TryGetValue(control.Name, out bool savedValue))
                control.Checked = savedValue;
        }
    }

    private static bool HasUserOptions => userAssetType != null && userOptions != null;

    private void buttonImportRawData_Click(object sender, EventArgs e)
    {
        using OpenFileDialog openFileDialog = new OpenFileDialog()
        {
            Multiselect = !isReplacing,
            Filter = GetImportFilter()
        };

        if (openFileDialog.ShowDialog() == DialogResult.OK)
        {
            ApplyDroppedFiles(filePaths, isReplacing ? [openFileDialog.FileName] : openFileDialog.FileNames, isReplacing);
            UpdateListBox();
        }
    }

    private void UpdateListBox()
    {
        listBox1.BeginUpdate();
        try
        {
            listBox1.Items.Clear();
            foreach (string s in filePaths)
                listBox1.Items.Add(Path.GetFileName(s));
        }
        finally
        {
            listBox1.EndUpdate();
        }
        buttonOK.Enabled = listBox1.Items.Count > 0;
    }

    private void listBox1_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Delete && listBox1.SelectedIndex >= 0 && listBox1.SelectedIndex < listBox1.Items.Count)
        {
            filePaths.RemoveAt(listBox1.SelectedIndex);
            UpdateListBox();
        }
    }

    private void buttonOK_Click(object sender, EventArgs e)
    {
        SaveUserOptions();
        Close();
    }

    private void checkBoxGenSimps_CheckedChanged(object sender, EventArgs e)
    {
        UpdateSimpsBoxes();
    }

    private void comboBoxAssetTypes_SelectedIndexChanged(object sender, EventArgs e)
    {
        UpdateAvailableCheckboxes();
    }

    private void checkBoxGeoTriangles_CheckedChanged(object sender, EventArgs e)
    {
        checkBoxCollTree.Enabled = checkBoxGeoTriangles.Checked;
    }

    private void checkBoxNativeData_CheckedChanged(object sender, EventArgs e)
    {
        if ((AssetType)comboBoxAssetTypes.SelectedItem == AssetType.BSP)
            return;

        bool isJSP = ((AssetType)comboBoxAssetTypes.SelectedItem) == AssetType.JSP;
        checkBoxTriStrips.Checked = checkBoxNativeData.Checked;
        checkBoxTriStrips.Enabled = !checkBoxNativeData.Checked;
        checkBoxGeoTriangles.Checked = !isJSP && !checkBoxNativeData.Checked;
        checkBoxGeoTriangles.Enabled = !isJSP && !checkBoxNativeData.Checked;
        checkBoxMultiAtomic.Checked = checkBoxNativeData.Checked;
        checkBoxMultiAtomic.Enabled = !checkBoxNativeData.Checked;
        checkBoxSolidSimps.Checked = !isJSP && !checkBoxNativeData.Checked;
        checkBoxBinMesh.Checked = checkBoxNativeData.Checked;
        checkBoxBinMesh.Enabled = !checkBoxNativeData.Checked;
    }

    public ImportModelSettings GetImportModelSettings()
    {
        return new ImportModelSettings()
        {
            TriStrips = checkBoxTriStrips.Checked,
            FlipUVs = checkBoxFlipUVs.Checked,
            IgnoreMeshColors = checkBoxIgnoreMeshColors.Checked,
            VertexColors = checkBoxVertexColors.Checked,
            TexCoords = checkBoxTexCoords.Checked,
            Normals = checkBoxNormals.Checked,
            GeoTriangles = checkBoxGeoTriangles.Checked,
            MultiAtomic = checkBoxMultiAtomic.Checked,
            NativeData = checkBoxNativeData.Checked,
            CollTree = checkBoxCollTree.Checked,
            BinMesh = checkBoxBinMesh.Checked
        };
    }

    public static RWVersion GetModelRenderWareVersion(GameVersion game) =>
        ImportModelCoordinator.GetModelRenderWareVersion(game);

    public static RWSection[] SplitClump(byte[] dff) =>
        ImportModelCoordinator.SplitClump(dff);

    private void listBox1_DragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
            e.Effect = DragDropEffects.Copy;
        else
            e.Effect = DragDropEffects.None;
    }

    private void listBox1_DragDrop(object sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0)
            return;
        ApplyDroppedFiles(filePaths, files, isReplacing);
        UpdateListBox();
    }
}
