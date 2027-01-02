using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Undo;
using Microsoft.Win32;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;
using IndustrialPark.MainWindow;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.Rendering;

namespace IndustrialPark;

public static class Program
{
    public static MainForm MainForm;
    public static ArchiveEditorManager ArchiveManager;
    public static List<ArchiveEditor> ArchiveEditors => ArchiveManager.ArchiveEditors;
    public static AssetEditorManager EditorManager;
    public static NameRepository NameRepository;
    public static Logger Logger;
    public static SharpRenderer Renderer;
    public static TextureManager TextureManager;
    public static ViewConfig ViewConfig;
    public static ViewControls ViewControls;
    public static AboutBox AboutBox;
    public static UserTemplateManager UserTemplateManager;
    public static UndoBuffer UndoBuffer;
    public static BuildISO BuildISO;
    public static AssetIDGenerator AssetIDGenerator;

    public static bool IsDarkMode;

    [ModuleInitializer]
    internal static void InitializeModule()
    {
        // Dependencies are staged in Library\, so the resolver must be registered before anything touches them.
        AssemblyLoadContext.Default.Resolving += ResolveDependencyAssembly;
        WinFormsAssetServicesInitializer.Initialize();
    }

    private static Assembly ResolveDependencyAssembly(AssemblyLoadContext context, AssemblyName assemblyName)
    {
        string assemblyPath = Path.Combine(AppContext.BaseDirectory, "Library", assemblyName.Name + ".dll");
        return File.Exists(assemblyPath) ? context.LoadFromAssemblyPath(assemblyPath) : null;
    }

    [STAThread]
    static void Main()
    {
        var culture = new System.Globalization.CultureInfo("en-us");
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = culture;
        System.Threading.Thread.CurrentThread.CurrentCulture = culture;

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (!SharpDevice.IsDirectX11Supported())
        {
            MessageBox.Show("DirectX11 feature level 11.0 is required to run Industrial Park. Maximum supported feature level is " + SharpDevice.GetSupportedFeatureLevel().ToString() + ". Please update your DirectX.");
            return;
        }

        Application.SetDefaultFont(new Font("Microsoft Sans Serif", 8.25f));

        ArchiveHostDefaults.Current = WinFormsArchiveHost.Instance;

        IPSettings ipSettings = LoadSettingsFile();

        UndoBuffer = new UndoBuffer();

        // Force Classic or Dark mode, because System mode mixes colors from both modes if the system mode is changed with the application running.
        IsDarkMode = GetIsDarkMode(ipSettings.ColorMode);
        Application.SetColorMode(IsDarkMode ? SystemColorMode.Dark : SystemColorMode.Classic);

        var visibilityRegistry = AssetVisibilityState.Default;
        ArchiveManager = new ArchiveEditorManager();
        Func<IEnumerable<IArchiveSession>> archiveSessionsProvider = () => ArchiveManager.ArchiveEditors;
        TextureManager = new TextureManager(archiveSessionsProvider: archiveSessionsProvider);
        EditorManager = new AssetEditorManager();
        NameRepository = new NameRepository();
        Logger = new Logger();

        try
        {
            MainForm = new MainForm(
                ipSettings,
                visibilityRegistry,
                TextureManager,
                archiveSessionsProvider,
                (renderControl, viewportHost) =>
                {
                    var renderer = new SharpRenderer(renderControl, TextureManager, viewportHost, visibilityRegistry);
                    TextureManager.AttachRenderContext(renderer);
                    Renderer = renderer;
                    return renderer;
                });
        }
        catch (Exception ex)
        {
            Renderer = null;
            MainForm = null;
            MessageBox.Show(
                "Error setting up DirectX11 renderer: " + ex.Message,
                "DirectX 11 Initialization Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }

        try
        {
            ViewConfig = new ViewConfig();
            ViewControls = new ViewControls();
            AboutBox = new AboutBox();
            UserTemplateManager = new UserTemplateManager();
            Application.Run(MainForm);
        }
        finally
        {
            DisposeSingletonForms();
        }
    }

    internal static IPSettings DeserializeSettingsOrDefault(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new IPSettings();

        try
        {
            return JsonConvert.DeserializeObject<IPSettings>(json) ?? new IPSettings();
        }
        catch (JsonException)
        {
            return new IPSettings();
        }
    }

    private static IPSettings LoadSettingsFile()
    {
        if (File.Exists(MainForm.PathToSettings))
        {
            try
            {
                return DeserializeSettingsOrDefault(File.ReadAllText(MainForm.PathToSettings));
            }
            catch
            {
            }
        }
        return new IPSettings();
    }

    internal static bool ResolveIsDarkMode(SystemColorMode colorMode, Func<object> readAppsUseLightTheme)
    {
        switch (colorMode)
        {
            case SystemColorMode.Dark:
                return true;
            case SystemColorMode.Classic:
                return false;
        }

        if (readAppsUseLightTheme == null)
            return false;

        object value;
        try
        {
            value = readAppsUseLightTheme();
        }
        catch
        {
            return false;
        }

        return value switch
        {
            int intValue => intValue == 0,
            uint uintValue => uintValue == 0,
            long longValue => longValue == 0,
            ulong ulongValue => ulongValue == 0,
            short shortValue => shortValue == 0,
            ushort ushortValue => ushortValue == 0,
            byte byteValue => byteValue == 0,
            sbyte sbyteValue => sbyteValue == 0,
            _ => false
        };
    }

    private static bool GetIsDarkMode(SystemColorMode ipLocalColorMode) =>
        ResolveIsDarkMode(
            ipLocalColorMode,
            () => Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme",
                1));

    internal static void DisposeSingletonForms() =>
        DisposeSingletonForms(onStepError: null);

    internal static void DisposeSingletonForms(Action<Exception> onStepError)
    {
        MainFormStartupTeardownCoordinator.RunTeardown(
        [
            () => DisposeSingletonForm(ref ViewConfig),
            () => DisposeSingletonForm(ref ViewControls),
            () => DisposeSingletonForm(ref AboutBox),
            () => DisposeSingletonForm(ref UserTemplateManager),
            () => DisposeSingletonForm(ref BuildISO),
            () => DisposeSingletonForm(ref AssetIDGenerator)
        ],
        onStepError: onStepError);
    }

    internal static void DisposeSingletonForm<T>(ref T form) where T : Form
    {
        T current = form;
        form = null;
        if (current != null && !current.IsDisposed)
            current.Dispose();
    }

    public static string ResourcesFolder => Path.Combine(Application.StartupPath, "Resources");
}
