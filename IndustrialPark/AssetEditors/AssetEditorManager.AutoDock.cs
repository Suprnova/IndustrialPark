using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System.Collections.Generic;
using System.Linq;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.MainWindow;

namespace IndustrialPark.AssetEditors;

public partial class AssetEditorManager
{
    public void OpenAutoDockedEditors(IEnumerable<Asset> assets, ArchiveEditor archive)
    {
        if (assets == null)
            return;
        OpenAutoDockedEditors(assets.Select(a => AssetEditorFactory.ResolveHostForAsset(a)), archive);
    }

    public void OpenAutoDockedEditors(IEnumerable<AssetHost> hosts, ArchiveEditor archive)
    {
        var mainForm = Program.MainForm;
        if (!AutoDockSelectedAssetEditors || hosts == null || !AssetEditorLifecycleHelper.IsMainFormLive(mainForm))
            return;

        var plannedHosts = AutoDockPlanner.PlanAutoDockedHosts(hosts, MainForm.MaxDockedEditors);
        if (plannedHosts.Count == 0)
            return;

        InternalEditor finalEditor = null;
        mainForm.RunDockedBatchUpdate(() =>
        {
            mainForm.ClearDockedAssetEditors(except: plannedHosts);
            OpenAssetEditorsCore((IList<AssetHost>)plannedHosts, openAnyway: true, location: null, forceDock: true, activateExisting: false);

            var finalHost = plannedHosts[^1];
            finalEditor = internalEditors.LastOrDefault(ie => !ie.IsDisposed && !ie.Disposing && AssetEditorFactory.MatchesHost(ie, finalHost))
                ?? internalEditors.LastOrDefault(ie => !ie.IsDisposed && !ie.Disposing && plannedHosts.Any(h => AssetEditorFactory.MatchesHost(ie, h)));

            if (finalEditor != null)
                mainForm.SelectDockedTab(finalEditor);

            mainForm.CloseDockPanelIfEmpty();
        });

        if (finalEditor != null && !finalEditor.IsDisposed && !finalEditor.Disposing)
            finalEditor.Activate();
    }
}
