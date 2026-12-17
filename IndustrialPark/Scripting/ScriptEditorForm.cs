using HipHopFile;
using IndustrialPark.Async;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;
using RenderWareFile;
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.Scripting;

public sealed class ScriptEditorForm : OwnerFocusForm
{
    private readonly RichTextBox scriptEditor;
    private readonly RichTextBox output;
    private readonly Button runButton;
    private readonly Button cancelButton;
    private readonly Font scriptEditorFont;
    private readonly Font outputFont;
    private readonly AsyncOperationRunner scriptRunner = new();
    private string currentFilePath;

    public ScriptEditorForm()
    {
        SuspendLayout();

        Text = "C# Script Editor";
        StartPosition = FormStartPosition.CenterParent;
        Width = 900;
        Height = 700;
        MinimumSize = new Size(600, 400);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(6)
        };
        layout.SuspendLayout();
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight
        };

        var openButton = new Button { Text = "Open", AutoSize = true };
        openButton.Click += OpenScript;
        var saveButton = new Button { Text = "Save", AutoSize = true };
        saveButton.Click += SaveScript;
        runButton = new Button { Text = "Run", AutoSize = true };
        runButton.Click += RunScript;
        cancelButton = new Button { Text = "Cancel", AutoSize = true, Enabled = false };
        cancelButton.Click += (_, _) => scriptRunner.Cancel();
        var warning = new Label
        {
            Text = "Only run trusted scripts; C# scripts have full process permissions.",
            AutoSize = true,
            Padding = new Padding(8, 8, 0, 0)
        };
        toolbar.Controls.Add(openButton);
        toolbar.Controls.Add(saveButton);
        toolbar.Controls.Add(runButton);
        toolbar.Controls.Add(cancelButton);
        toolbar.Controls.Add(warning);

        scriptEditorFont = new Font(FontFamily.GenericMonospace, 10);
        scriptEditor = new RichTextBox
        {
            Dock = DockStyle.Fill,
            Font = scriptEditorFont,
            AcceptsTab = true,
            WordWrap = false,
            Text = "Log(\"Hello from Industrial Park!\");"
        };

        outputFont = new Font(FontFamily.GenericMonospace, 9);
        output = new RichTextBox
        {
            Dock = DockStyle.Fill,
            Font = outputFont,
            ReadOnly = true,
            WordWrap = false
        };

        var splitContainer = new SplitContainer
        {
            Size = new Size(880, 600),
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            Panel1MinSize = 100,
            Panel2MinSize = 100,
            SplitterDistance = 400
        };
        splitContainer.Panel1.Controls.Add(scriptEditor);
        splitContainer.Panel2.Controls.Add(output);

        layout.Controls.Add(toolbar, 0, 0);
        layout.Controls.Add(splitContainer, 0, 1);
        Controls.Add(layout);
        layout.ResumeLayout(false);
        ResumeLayout(false);
    }

    internal const string ScriptPrelude = """
        using AssetType = EvilHop.Common.AssetType;
        using DynamicKind = EvilHop.Assets.DynamicKind;
        using LayerType = EvilHop.Common.LayerType;
        using Platform = EvilHop.Common.Platform;
        """;

    internal static ScriptOptions CreateScriptOptions() => ScriptOptions.Default
        .AddReferences(typeof(ScriptGlobals).Assembly)
        .AddReferences(typeof(HipFile).Assembly)
        .AddReferences(typeof(GameVersion).Assembly)
        .AddReferences(typeof(DynamicKind).Assembly)
        .AddReferences(typeof(RWSection).Assembly)
        .AddReferences(typeof(SharpDX.Vector3).Assembly)
        .AddImports(
            "EvilHop.Common",
            "HipHopFile",
            "IndustrialPark.Assets",
            "IndustrialPark.Archives",
            "IndustrialPark.Scripting",
            "SharpDX",
            "SharpDX.Mathematics",
            "System",
            "System.Collections.Generic",
            "System.IO",
            "System.Linq",
            "System.Text",
            "System.Text.Json",
            "RenderWareFile");

    internal static Script<object> CreateScript(string code) =>
        CSharpScript.Create(ScriptPrelude, CreateScriptOptions(), typeof(ScriptGlobals))
            .ContinueWith(code);

    private async void RunScript(object sender, EventArgs e)
    {
        if (scriptRunner.IsRunning || IsDisposed || Disposing)
            return;

        string code = scriptEditor.Text;
        string scriptLabel = Path.GetFileName(currentFilePath) ?? "script";

        runButton.Enabled = false;
        cancelButton.Enabled = true;
        AppendOutput($"Running {scriptLabel}...");

        try
        {
            ScriptGlobals globals = new ScriptGlobals(AppendOutput);
            var state = await scriptRunner.RunAsync(
                async (_, ct) => await CreateScript(code).RunAsync(globals, ct).ConfigureAwait(false));
            if (state?.ReturnValue != null)
                AppendOutput(state.ReturnValue.ToString());
            AppendOutput("Script completed.");
        }
        catch (OperationCanceledException)
        {
            AppendOutput("Script canceled.");
        }
        catch (CompilationErrorException ex)
        {
            AppendOutput(string.Join(Environment.NewLine, ex.Diagnostics.Select(diagnostic => diagnostic.ToString())));
        }
        catch (Exception ex)
        {
            AppendOutput(ex.ToString());
        }
        finally
        {
            if (!IsDisposed && !Disposing)
            {
                runButton.Enabled = true;
                cancelButton.Enabled = false;
            }
        }
    }

    private void OpenScript(object sender, EventArgs e)
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "C# scripts (*.csx;*.cs)|*.csx;*.cs|All files (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            scriptEditor.Text = File.ReadAllText(dialog.FileName);
            currentFilePath = dialog.FileName;
            Text = $"C# Script Editor - {Path.GetFileName(currentFilePath)}";
        }
        catch (Exception ex)
        {
            System.Windows.Forms.MessageBox.Show(this, ex.Message, "Could not open script", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SaveScript(object sender, EventArgs e)
    {
        if (string.IsNullOrEmpty(currentFilePath))
        {
            using var dialog = new SaveFileDialog
            {
                Filter = "C# scripts (*.csx)|*.csx|C# files (*.cs)|*.cs|All files (*.*)|*.*",
                DefaultExt = "csx",
                AddExtension = true
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            currentFilePath = dialog.FileName;
        }

        try
        {
            File.WriteAllText(currentFilePath, scriptEditor.Text);
            Text = $"C# Script Editor - {Path.GetFileName(currentFilePath)}";
        }
        catch (Exception ex)
        {
            System.Windows.Forms.MessageBox.Show(this, ex.Message, "Could not save script", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    internal void AppendOutput(string text)
    {
        if (IsDisposed || Disposing || output.IsDisposed)
            return;

        if (InvokeRequired)
        {
            if (!IsHandleCreated)
                return;

            try
            {
                BeginInvoke(new Action<string>(AppendOutput), text);
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
            return;
        }

        output.AppendText(text + Environment.NewLine);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        scriptRunner.Cancel();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            scriptRunner.Cancel();
            scriptRunner.Dispose();
        }

        base.Dispose(disposing);

        if (disposing)
        {
            scriptEditorFont?.Dispose();
            outputFont?.Dispose();
        }
    }
}
