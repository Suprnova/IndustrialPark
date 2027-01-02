using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Other;
using static IndustrialPark.Models.Assimp_IO;

namespace IndustrialPark.ArchiveEditors.Dialogs;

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
        if (a.ShowDialog(ModalOwnerResolver.Resolve(owner)) != DialogResult.OK || a.filePaths == null || !a.filePaths.Any())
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
        if (a.ShowDialog(ModalOwnerResolver.Resolve(owner)) != DialogResult.OK || a.filePaths == null || !a.filePaths.Any())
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
        Func<bool> canShowUi) =>
        ImportModelCoordinator.CanShowPostAwaitUi(owner, cancellationToken, canShowUi);

    internal static Task<ImportModelResult> RunBatchModelImportAsync(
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
        Action<string> showError = null) =>
        ImportModelCoordinator.RunBatchModelImportAsync(
            coordinator,
            importWork,
            fileCount,
            assetType,
            overwrite,
            generateSimps,
            ledgeGrabSimps,
            piptVColors,
            visibleSimps,
            solidSimps,
            owner,
            cancellationToken,
            canShowUi,
            showError);

    internal static Task<byte[]> RunSingleModelImportAsync(
        AsyncProgressCoordinator coordinator,
        string fileName,
        Func<IProgress<OperationProgress>, CancellationToken, Task<byte[]>> importWork,
        IWin32Window owner = null,
        CancellationToken cancellationToken = default,
        Func<bool> canShowUi = null,
        Action<string> showError = null) =>
        ImportModelCoordinator.RunSingleModelImportAsync(
            coordinator,
            fileName,
            importWork,
            owner,
            cancellationToken,
            canShowUi,
            showError);

    private List<string> filePaths;
    private bool isReplacing;
    private Platform platform;
    private AssetType assetType => comboBoxAssetTypes.SelectedItem is AssetType selectedType ? selectedType : AssetType.Model;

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

    private ImportModelOptionMatrix ComputeCurrentOptionMatrix() =>
        ImportModelCoordinator.ComputeOptionMatrix(
            assetType,
            platform,
            isReplacing,
            currentOverwriteChecked: checkBoxOverwrite.Checked,
            currentNormalsChecked: checkBoxNormals.Checked,
            currentVertexColorsChecked: checkBoxVertexColors.Checked,
            currentGenSimpsChecked: checkBoxGenSimps.Checked,
            currentFlipUVsChecked: checkBoxFlipUVs.Checked,
            currentTexCoordsChecked: checkBoxTexCoords.Checked,
            currentTriStripsChecked: checkBoxTriStrips.Checked);

    private static void ApplyCheckboxState(CheckBox checkBox, ImportModelCheckboxState state)
    {
        checkBox.Enabled = state.Enabled;
        checkBox.Checked = state.Checked;
    }

    private void ApplyOptionMatrix()
    {
        ImportModelOptionMatrix matrix = ComputeCurrentOptionMatrix();

        ApplyCheckboxState(checkBoxFlipUVs, matrix.FlipUVs);
        ApplyCheckboxState(checkBoxCreatePIPT, matrix.CreatePIPT);
        ApplyCheckboxState(checkBoxOverwrite, matrix.Overwrite);
        ApplyCheckboxState(checkBoxNoMaterials, matrix.NoMaterials);
        ApplyCheckboxState(checkBoxSplitClump, matrix.SplitClump);
        ApplyCheckboxState(checkBoxTexCoords, matrix.TexCoords);
        ApplyCheckboxState(checkBoxNormals, matrix.Normals);
        ApplyCheckboxState(checkBoxVertexColors, matrix.VertexColors);
        ApplyCheckboxState(checkBoxNativeData, matrix.NativeData);
        ApplyCheckboxState(checkBoxTriStrips, matrix.TriStrips);
        ApplyCheckboxState(checkBoxMultiAtomic, matrix.MultiAtomic);
        ApplyCheckboxState(checkBoxIgnoreMeshColors, matrix.IgnoreMeshColors);
        ApplyCheckboxState(checkBoxBinMesh, matrix.BinMesh);
        ApplyCheckboxState(checkBoxGeoTriangles, matrix.GeoTriangles);
        ApplyCheckboxState(checkBoxCollTree, matrix.CollTree);
        ApplySimpOptionMatrix(matrix);
    }

    private void ApplySimpOptionMatrix(ImportModelOptionMatrix matrix)
    {
        grpSIMP.Enabled = matrix.SimpGroupEnabled;
        ApplyCheckboxState(checkBoxGenSimps, matrix.GenSimps);
        ApplyCheckboxState(checkBoxSolidSimps, matrix.SolidSimps);
        ApplyCheckboxState(checkBoxVisibleSimps, matrix.VisibleSimps);
        ApplyCheckboxState(checkBoxLedgeGrab, matrix.LedgeGrab);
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

        if (checkBoxGenSimps.Enabled)
        {
            Dictionary<string, bool> genSimpsResolved = ImportModelCoordinator.ResolveRestoredOptions(
                userOptions,
                new Dictionary<string, (bool Enabled, bool DefaultChecked)>
                {
                    [nameof(checkBoxGenSimps)] = (checkBoxGenSimps.Enabled, checkBoxGenSimps.Checked),
                });
            checkBoxGenSimps.Checked = genSimpsResolved[nameof(checkBoxGenSimps)];
        }

        Dictionary<string, (bool Enabled, bool DefaultChecked)> currentConstraints =
            controls.ToDictionary(c => c.Name, c => (c.Enabled, c.Checked));
        Dictionary<string, bool> resolved = ImportModelCoordinator.ResolveRestoredOptions(userOptions, currentConstraints);

        foreach (var control in controls)
        {
            if (control.Enabled)
                control.Checked = resolved[control.Name];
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

        if (openFileDialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK)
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
        ApplySimpOptionMatrix(ComputeCurrentOptionMatrix());
    }

    private void comboBoxAssetTypes_SelectedIndexChanged(object sender, EventArgs e)
    {
        ApplyOptionMatrix();
    }

    private void checkBoxGeoTriangles_CheckedChanged(object sender, EventArgs e)
    {
        checkBoxCollTree.Enabled = checkBoxGeoTriangles.Checked;
        if (!checkBoxGeoTriangles.Checked)
            checkBoxCollTree.Checked = false;
    }

    private void checkBoxNativeData_CheckedChanged(object sender, EventArgs e)
    {
        if (comboBoxAssetTypes.SelectedItem is not AssetType selectedType || selectedType == AssetType.BSP)
            return;

        bool isJSP = selectedType == AssetType.JSP;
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
