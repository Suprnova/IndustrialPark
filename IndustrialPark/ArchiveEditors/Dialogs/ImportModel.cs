using HipHopFile;
using IndustrialPark.Archives;
using IndustrialPark.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using static IndustrialPark.Models.Assimp_IO;

namespace IndustrialPark.ArchiveEditors;

public partial class ImportModel : Form
{
    public static async Task<ImportModelResult> GetImportDataAsync(GameVersion game, Platform platform, IWin32Window owner = null)
    {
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

        using var runner = new AsyncOperationRunner();
        using var progressBar = new ProgressBar("Importing Models", cancellable: true);
        progressBar.CancelRequested += (_, _) => runner.Cancel();
        progressBar.ReportProgress(OperationProgress.Create(0, filePaths.Count, "Preparing model import..."));
        progressBar.Show(owner);

        var errors = new List<string>();
        List<List<AssetRecord>> assetCollections;

        try
        {
            assetCollections = await runner.RunAsync(async (progress, ct) =>
            {
                ReadFileMethods.treatStuffAsByteArray = false;
                var collections = new List<List<AssetRecord>>();

                for (int i = 0; i < filePaths.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();

                    string filePath = filePaths[i];
                    string assetName = Path.GetFileNameWithoutExtension(filePath);
                    progress.Report(OperationProgress.Create(i, filePaths.Count, assetName));

                    if (assetType == AssetType.JSP || assetType == AssetType.Model)
                    {
                        try
                        {
                            byte[] assetData = Path.GetExtension(filePath).ToLower().Equals(".dff")
                                ? await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false)
                                : ReadFileMethods.ExportRenderWareFile(CreateDFFFromAssimp(filePath, settings), GetModelRenderWareVersion(game));

                            ct.ThrowIfCancellationRequested();

                            if (assetType == AssetType.JSP)
                            {
                                byte[][] clumps = splitClump
                                    ? SplitClump(assetData).Select(c => ReadFileMethods.ExportRenderWareFile(c, GetModelRenderWareVersion(game))).ToArray()
                                    : [assetData];

                                var clumpRecords = clumps.Select((data, idx) => new AssetRecord($"{assetName}{idx}", assetType, AssetService.AssetFlagsFromAssetType(assetType), data, game, platform));
                                collections.Add([.. clumpRecords]);
                            }
                            else
                            {
                                collections.Add([new AssetRecord(assetName, assetType, AssetService.AssetFlagsFromAssetType(assetType), assetData, game, platform)]);
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            errors.Add($"Model {assetName} could not be imported:\n{ex.Message}");
                        }
                    }
                    else // BSP
                    {
                        assetName += ".bsp";
                        try
                        {
                            byte[] assetData = Path.GetExtension(filePath).ToLower().Equals(".bsp")
                                ? await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false)
                                : ReadFileMethods.ExportRenderWareFile(CreateBSPFromAssimp(filePath, settings), GetModelRenderWareVersion(game));

                            collections.Add([new AssetRecord(assetName, assetType, AssetService.AssetFlagsFromAssetType(assetType), assetData, game, platform)]);
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            errors.Add($"Model {assetName} could not be imported:\n{ex.Message}");
                        }
                    }

                    progress.Report(OperationProgress.Create(i + 1, filePaths.Count, assetName));
                }

                return collections;
            }, progressBar.CreateProgress(), progressBar.CancellationToken);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            if (!progressBar.IsDisposed)
                progressBar.Close();
        }

        if (errors.Count > 0)
        {
            MessageBox.Show(
                string.Join("\n\n", errors),
                "Error Importing Model",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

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

    public static async Task<byte[]> GetSingleModelAsync(GameVersion game, Platform platform, AssetType assetType, IWin32Window owner = null)
    {
        using ImportModel a = new ImportModel(game, platform, assetType);
        if (a.ShowDialog(owner) != DialogResult.OK || a.filePaths == null || !a.filePaths.Any())
            return null;

        string filePath = a.filePaths[0];
        ImportModelSettings settings = a.GetImportModelSettings();

        using var runner = new AsyncOperationRunner();
        using var progressBar = new ProgressBar("Importing Model", cancellable: true);
        progressBar.CancelRequested += (_, _) => runner.Cancel();
        progressBar.ReportProgress(OperationProgress.Indeterminate($"Converting {Path.GetFileName(filePath)}..."));
        progressBar.Show(owner);

        try
        {
            return await runner.RunAsync(async (_, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                ReadFileMethods.treatStuffAsByteArray = false;

                if (assetType == AssetType.Model || assetType == AssetType.JSP)
                {
                    return Path.GetExtension(filePath).ToLower().Equals(".dff")
                        ? await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false)
                        : ReadFileMethods.ExportRenderWareFile(CreateDFFFromAssimp(filePath, settings), GetModelRenderWareVersion(game));
                }
                if (assetType == AssetType.BSP)
                {
                    return Path.GetExtension(filePath).ToLower().Equals(".bsp")
                        ? await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false)
                        : ReadFileMethods.ExportRenderWareFile(CreateBSPFromAssimp(filePath, settings), GetModelRenderWareVersion(game));
                }

                return null;
            }, progressBar.CreateProgress(), progressBar.CancellationToken);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Model could not be imported:\n{ex.Message}",
                "Error Importing Model",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return null;
        }
        finally
        {
            if (!progressBar.IsDisposed)
                progressBar.Close();
        }
    }

    public static ImportModelResult GetImportData(GameVersion game, Platform platform)
    {
        using ImportModel a = new ImportModel(game, platform, null);
        if (a.ShowDialog() != DialogResult.OK || a.filePaths == null || !a.filePaths.Any())
            return null;

        ReadFileMethods.treatStuffAsByteArray = false;

        var assetCollections = new List<List<AssetRecord>>();

        foreach (string filePath in a.filePaths)
        {
            string assetName = Path.GetFileNameWithoutExtension(filePath);

            if (a.assetType == AssetType.JSP || a.assetType == AssetType.Model)
            {
                try
                {
                    byte[] assetData = Path.GetExtension(filePath).ToLower().Equals(".dff") ?
                        File.ReadAllBytes(filePath) :
                        ReadFileMethods.ExportRenderWareFile(CreateDFFFromAssimp(filePath, a.GetImportModelSettings()), GetModelRenderWareVersion(game));

                    if (a.assetType == AssetType.JSP)
                    {
                        byte[][] clumps = a.checkBoxSplitClump.Checked ?
                        SplitClump(assetData).Select(c => ReadFileMethods.ExportRenderWareFile(c, GetModelRenderWareVersion(game))).ToArray() :
                        [assetData];

                        var clumpRecords = clumps.Select((data, i) => new AssetRecord($"{assetName}{i}", a.assetType, AssetService.AssetFlagsFromAssetType(a.assetType), data, game, platform));
                        assetCollections.Add([.. clumpRecords]);
                    }
                    else
                    {
                        assetCollections.Add([new AssetRecord(assetName, a.assetType, AssetService.AssetFlagsFromAssetType(a.assetType), assetData, game, platform)]);
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Model {assetName} could not be imported:\n{ex.Message}",
                        "Error Importing Model",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }
            else // BSP
            {
                assetName += ".bsp";
                try
                {
                    //byte[] assetData = Path.GetExtension(filePath).ToLower().Equals(".bsp") ?
                    //    File.ReadAllBytes(filePath) :
                    //    RwUtility.PerformBSPConversion(filePath, game,
                    //    a.checkBoxNormals.Checked,
                    //    a.checkBoxVertexColors.Checked,
                    //    a.checkBoxTexCoords.Checked,
                    //    a.checkBoxTriStrips.Checked,
                    //    a.checkBoxIgnoreMeshColors.Checked,
                    //    a.checkBoxNoMaterials.Checked,
                    //    a.checkBoxFlipUVs.Checked,
                    //    a.checkBoxCollTree.Checked);

                    byte[] assetData = Path.GetExtension(filePath).ToLower().Equals(".bsp") ?
                        File.ReadAllBytes(filePath) :
                        ReadFileMethods.ExportRenderWareFile(CreateBSPFromAssimp(filePath, a.GetImportModelSettings()), GetModelRenderWareVersion(game));

                    assetCollections.Add([new AssetRecord(assetName, a.assetType, AssetService.AssetFlagsFromAssetType(a.assetType), assetData, game, platform)]);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Model {assetName} could not be imported:\n{ex.Message}",
                        "Error Importing Model",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }
        }

        return new ImportModelResult()
        {
            AssetCollections = assetCollections,
            AssetType = a.assetType,
            Overwrite = a.checkBoxOverwrite.Checked,
            GenerateSimps = a.checkBoxGenSimps.Checked,
            LedgeGrabSimps = a.checkBoxLedgeGrab.Checked,
            PiptVColors = a.checkBoxCreatePIPT.Checked,
            VisibleSimps = a.checkBoxVisibleSimps.Checked,
            SolidSimps = a.checkBoxSolidSimps.Checked,
        };
    }

    public static byte[] GetSingleModel(GameVersion game, Platform platform, AssetType assetType)
    {
        using ImportModel a = new ImportModel(game, platform, assetType);
        if (a.ShowDialog() != DialogResult.OK || a.filePaths == null || !a.filePaths.Any())
            return null;

        ReadFileMethods.treatStuffAsByteArray = false;

        try
        {
            if (assetType == AssetType.Model || assetType == AssetType.JSP)
            {
                return Path.GetExtension(a.filePaths[0]).ToLower().Equals(".dff") ? File.ReadAllBytes(a.filePaths[0]) :
                    ReadFileMethods.ExportRenderWareFile(CreateDFFFromAssimp(a.filePaths[0], a.GetImportModelSettings()), GetModelRenderWareVersion(game));
            }
            if (assetType == AssetType.BSP)
            {
                return Path.GetExtension(a.filePaths[0]).ToLower().Equals(".bsp") ? File.ReadAllBytes(a.filePaths[0]) :
                       ReadFileMethods.ExportRenderWareFile(CreateBSPFromAssimp(a.filePaths[0], a.GetImportModelSettings()), GetModelRenderWareVersion(game));
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Model could not be imported:\n{ex.Message}",
                "Error Importing Model",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        return null;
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

        comboBoxAssetTypes.Items.Add(AssetType.Model);
        if (game is not GameVersion.N100F)
            comboBoxAssetTypes.Items.Add(AssetType.JSP);
        if (game is GameVersion.N100F or GameVersion.BFBB)
            comboBoxAssetTypes.Items.Add(AssetType.BSP);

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
        checkBoxLedgeGrab,
    ];

    private void SaveUserOptions()
    {
        userAssetType = assetType;
        userOptions = [];
        foreach (var control in controls)
            userOptions[control.Name] = control.Checked;
    }

    private void LoadUserOptions()
    {
        if (userAssetType.HasValue)
            comboBoxAssetTypes.SelectedItem = userAssetType.Value;
        foreach (var control in controls)
            control.Checked = userOptions[control.Name];
    }

    private static bool HasUserOptions => userAssetType != null && userOptions != null;

    private void buttonImportRawData_Click(object sender, EventArgs e)
    {
        OpenFileDialog openFileDialog = new OpenFileDialog()
        {
            Multiselect = !isReplacing,
            Filter = GetImportFilter()
        };

        if (openFileDialog.ShowDialog() == DialogResult.OK)
        {
            if (isReplacing)
            {
                filePaths.Clear();
                filePaths.Add(openFileDialog.FileName);
            }
            else
            {
                foreach (string s in openFileDialog.FileNames)
                    filePaths.Add(s);
            }

            UpdateListBox();
        }
    }

    private void UpdateListBox()
    {
        listBox1.Items.Clear();
        foreach (string s in filePaths)
            listBox1.Items.Add(Path.GetFileName(s));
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

    public static RWVersion GetModelRenderWareVersion(GameVersion game)
    {
        return game switch
        {
            GameVersion.N100F => new RWVersion(3, 1),
            _ => new RWVersion(3, 5)
        };
    }

    /// <summary>
    /// Splits a single clump to 3 smaller ones with balanced geometry count. 
    /// Very primitive and only guaranteed to work with imported JSP's.
    /// </summary>
    /// <param name="dff"></param>
    /// <returns>3 <see cref="Clump_0010"/>s</returns>
    /// <exception cref="Exception"></exception>
    public static RWSection[] SplitClump(byte[] dff)
    {
        List<RWSection> clumps = new();

        if (ReadFileMethods.ReadRenderWareFile(dff)[0] is Clump_0010 clump)
        {
            if (clump.geometryList.geometryList.Length < 3)
                throw new Exception("Clump needs to have at least 3 geometries for splitting");

            List<Frame> frames = new();
            List<Geometry_000F> geometries = new();
            List<Atomic_0014> atomics = new();

            int start = 0;
            for (int i = 0; i < 3; i++)
            {
                int step = (clump.atomicList.Length - start + (3 - i - 1)) / (3 - i);
                int newIndex = 0;
                for (int atomIndex = start; atomIndex < start + step; atomIndex++)
                {
                    Atomic_0014 atomic = clump.atomicList[atomIndex];

                    frames.Add(clump.frameList.frameListStruct.frames[atomic.atomicStruct.frameIndex]);
                    geometries.Add(clump.geometryList.geometryList[atomic.atomicStruct.geometryIndex]);

                    atomic.atomicStruct.geometryIndex = atomic.atomicStruct.frameIndex = newIndex++;
                    atomics.Add(atomic);
                }

                clumps.Add(new Clump_0010(
                    frameList: new FrameList_000E(
                        [.. frames],
                        [.. Enumerable.Range(0, frames.Count).Select(_ => new Extension_0003())]
                    ),
                    geometryList: new GeometryList_001A([.. geometries]),
                    atomicList: [.. atomics],
                    clumpExtension: new Extension_0003()
                ));
                frames.Clear();
                geometries.Clear();
                atomics.Clear();
                start += step;
            }
        }
        return clumps.ToArray();
    }

    private void listBox1_DragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
            e.Effect = DragDropEffects.Copy;
        else
            e.Effect = DragDropEffects.None;
    }

    private void listBox1_DragDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files)
            return;
        foreach (string file in files)
            filePaths.Add(file);
        UpdateListBox();
    }
}
