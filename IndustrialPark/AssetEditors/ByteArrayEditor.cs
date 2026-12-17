using System;
using System.ComponentModel;
using System.Drawing.Design;
using System.IO;
using System.Windows.Forms;

namespace IndustrialPark.Assets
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

    internal sealed class WinFormsByteArrayFileDialogService : IByteArrayFileDialogService
    {
        public static WinFormsByteArrayFileDialogService Instance { get; } = new();

        public bool TryPickImportFile(out string filePath)
        {
            using var openFile = new OpenFileDialog();
            if (openFile.ShowDialog() == DialogResult.OK)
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
            if (saveFile.ShowDialog() == DialogResult.OK)
            {
                filePath = saveFile.FileName;
                return true;
            }

            filePath = null;
            return false;
        }
    }

    public class ByteArrayEditor : UITypeEditor
    {
        private readonly IByteArrayFileDialogService fileDialogService;

        public ByteArrayEditor()
            : this(null)
        {
        }

        public ByteArrayEditor(IByteArrayFileDialogService fileDialogService)
        {
            this.fileDialogService = fileDialogService;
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

            bool isImport = string.Equals(
                context?.PropertyDescriptor?.Name,
                nameof(CutsceneDataData.ImportData),
                StringComparison.Ordinal);

            if (isImport)
            {
                if (dialogService.TryPickImportFile(out string filePath) && !string.IsNullOrEmpty(filePath))
                {
                    target.ImportByteArray(File.ReadAllBytes(filePath));
                    return "imported";
                }
            }
            else
            {
                if (dialogService.TryPickExportFile(out string filePath) && !string.IsNullOrEmpty(filePath))
                    File.WriteAllBytes(filePath, target.ExportByteArray() ?? Array.Empty<byte>());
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
