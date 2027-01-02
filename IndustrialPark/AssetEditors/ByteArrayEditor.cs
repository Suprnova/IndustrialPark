using System;
using System.ComponentModel;
using System.Drawing.Design;
using System.IO;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.Assets;

namespace IndustrialPark.AssetEditors
{
    public interface IByteArrayTransferTarget
    {
        byte[] ExportByteArray();
        void ImportByteArray(byte[] data);
    }

    public interface IByteArrayFileDialogService
    {
        bool TryPickImportFile(out string filePath);
        bool TryPickExportFile(out string filePath);
    }

    public interface IByteArrayFileIoService
    {
        byte[] ReadAllBytes(string filePath);
        void WriteAllBytes(string filePath, byte[] data);
    }

    public interface IByteArrayErrorReporter
    {
        void ReportError(string title, string message, Exception exception);
    }

    internal sealed class WinFormsByteArrayFileDialogService : IByteArrayFileDialogService
    {
        public static WinFormsByteArrayFileDialogService Instance { get; } = new();

        public bool TryPickImportFile(out string filePath)
        {
            using var openFile = new OpenFileDialog();
            if (openFile.ShowDialog(ModalOwnerResolver.Resolve()) == DialogResult.OK)
            {
                filePath = openFile.FileName;
                return true;
            }

            filePath = null;
            return false;
        }

        public bool TryPickExportFile(out string filePath)
        {
            using var saveFile = new SaveFileDialog();
            if (saveFile.ShowDialog(ModalOwnerResolver.Resolve()) == DialogResult.OK)
            {
                filePath = saveFile.FileName;
                return true;
            }

            filePath = null;
            return false;
        }
    }

    internal sealed class SystemByteArrayFileIoService : IByteArrayFileIoService
    {
        public static SystemByteArrayFileIoService Instance { get; } = new();

        public byte[] ReadAllBytes(string filePath) => File.ReadAllBytes(filePath);

        public void WriteAllBytes(string filePath, byte[] data) => File.WriteAllBytes(filePath, data);
    }

    internal sealed class WinFormsByteArrayErrorReporter : IByteArrayErrorReporter
    {
        private readonly Func<IWin32Window> resolveOwner;
        private readonly Action<IWin32Window, string, string, MessageBoxButtons, MessageBoxIcon> showMessage;

        public static WinFormsByteArrayErrorReporter Instance { get; } = new();

        internal WinFormsByteArrayErrorReporter(
            Func<IWin32Window> resolveOwner = null,
            Action<IWin32Window, string, string, MessageBoxButtons, MessageBoxIcon> showMessage = null)
        {
            this.resolveOwner = resolveOwner ?? (() => ModalOwnerResolver.Resolve());
            this.showMessage = showMessage ?? ((owner, text, caption, buttons, icon) =>
                MessageBox.Show(owner, text, caption, buttons, icon));
        }

        public void ReportError(string title, string message, Exception exception)
        {
            showMessage(resolveOwner(), message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    public class ByteArrayEditor : UITypeEditor
    {
        private readonly IByteArrayFileDialogService fileDialogService;
        private readonly IByteArrayFileIoService fileIoService;
        private readonly IByteArrayErrorReporter errorReporter;

        public ByteArrayEditor()
            : this(null, null, null)
        {
        }

        public ByteArrayEditor(IByteArrayFileDialogService fileDialogService)
            : this(fileDialogService, null, null)
        {
        }

        public ByteArrayEditor(
            IByteArrayFileDialogService fileDialogService,
            IByteArrayFileIoService fileIoService,
            IByteArrayErrorReporter errorReporter = null)
        {
            this.fileDialogService = fileDialogService;
            this.fileIoService = fileIoService;
            this.errorReporter = errorReporter;
        }

        public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext context)
        {
            return UITypeEditorEditStyle.Modal;
        }

        public override object EditValue(ITypeDescriptorContext context, IServiceProvider provider, object value)
        {
            IByteArrayTransferTarget target = ResolveTransferTarget(context);
            if (target == null)
                return value;

            IByteArrayFileDialogService dialogService =
                provider?.GetService(typeof(IByteArrayFileDialogService)) as IByteArrayFileDialogService
                ?? fileDialogService
                ?? WinFormsByteArrayFileDialogService.Instance;

            IByteArrayFileIoService ioService =
                provider?.GetService(typeof(IByteArrayFileIoService)) as IByteArrayFileIoService
                ?? fileIoService
                ?? SystemByteArrayFileIoService.Instance;

            IByteArrayErrorReporter reporter =
                provider?.GetService(typeof(IByteArrayErrorReporter)) as IByteArrayErrorReporter
                ?? errorReporter
                ?? WinFormsByteArrayErrorReporter.Instance;

            bool isImport = string.Equals(
                context?.PropertyDescriptor?.Name,
                nameof(CutsceneDataData.ImportData),
                StringComparison.Ordinal);

            if (isImport)
            {
                if (dialogService.TryPickImportFile(out string filePath) && !string.IsNullOrEmpty(filePath))
                {
                    try
                    {
                        byte[] imported = ioService.ReadAllBytes(filePath);
                        target.ImportByteArray(imported);
                        return "imported";
                    }
                    catch (Exception ex)
                    {
                        reporter.ReportError(
                            "Error",
                            $"Unable to import binary data from '{filePath}': {ex.Message}",
                            ex);
                        return value;
                    }
                }
            }
            else
            {
                if (dialogService.TryPickExportFile(out string filePath) && !string.IsNullOrEmpty(filePath))
                {
                    try
                    {
                        ioService.WriteAllBytes(filePath, target.ExportByteArray() ?? Array.Empty<byte>());
                    }
                    catch (Exception ex)
                    {
                        reporter.ReportError(
                            "Error",
                            $"Unable to export binary data to '{filePath}': {ex.Message}",
                            ex);
                    }
                }
            }

            return value;
        }

        private static IByteArrayTransferTarget ResolveTransferTarget(ITypeDescriptorContext context)
        {
            object instance = context?.Instance;
            if (instance is DynamicTypeDescriptor dtd)
                instance = dtd.Component;
            else if (instance is object[] array && array.Length > 0)
                instance = array[0] is DynamicTypeDescriptor firstDtd ? firstDtd.Component : array[0];

            return instance as IByteArrayTransferTarget;
        }
    }
}
