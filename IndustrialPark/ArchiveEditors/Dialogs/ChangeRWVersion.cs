using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Archives;
using RenderWareFile;
using RenderWareFile.Sections;
using IndustrialPark.Other;

namespace IndustrialPark.ArchiveEditors.Dialogs
{
    public partial class ChangeRWVersion : Form
    {
        public ChangeRWVersion(string assetName, byte[] data)
        {
            InitializeComponent();
            Text = assetName;
            labelCurVersion.Text = ParseHeaderVersion(data).ToString();
        }

        internal static RWVersion ParseHeaderVersion(byte[] data)
        {
            if (data == null || data.Length < 12)
                return RWVersion.Undefined;

            return new RWVersion(BitConverter.ToInt32(data, 8));
        }

        public static byte[] ChangeVersion(string assetName, byte[] data, ref RWVersion? targetVersion, ref bool rememberForAll, IWin32Window owner = null)
        {
            if (rememberForAll && targetVersion.HasValue)
            {
                return ModifyVersion(data, targetVersion.Value);
            }

            using (var dialog = new ChangeRWVersion(assetName, data))
            {
                if (dialog.ShowDialog(ModalOwnerResolver.Resolve(owner)) == DialogResult.OK)
                {
                    rememberForAll = dialog.checkBoxRemember.Checked;
                    targetVersion = dialog.TargetRWVersion;
                    return ModifyVersion(data, dialog.TargetRWVersion);
                }
                else
                {
                    rememberForAll = dialog?.checkBoxRemember?.Checked ?? true;
                    targetVersion = RWVersion.Undefined;
                    return data;
                }
            }
        }

        private RWVersion TargetRWVersion => new RWVersion((byte)numericUpDownRenderware.Value, (byte)numericUpDownMajor.Value, (byte)numericUpDownMinor.Value, (byte)numericUpDownBinary.Value);

        internal static byte[] ModifyVersion(byte[] file, RWVersion? version) =>
            ModifyVersion(file, version, ReadFileMethods.ReadRenderWareFile, ReadFileMethods.ExportRenderWareFile);

        internal static byte[] ModifyVersion(
            byte[] file,
            RWVersion? version,
            Func<byte[], RWSection[]> readSections,
            Func<RWSection[], RWVersion, byte[]> exportSections)
        {
            if (file == null || file.Length < 12 || version == null || version == RWVersion.Undefined || readSections == null || exportSections == null)
                return file;

            return RenderWareModelSectionUtility.ExecuteWithTreatStuffAsByteArray(
                true,
                () =>
                {
                    try
                    {
                        RWSection[] rws = readSections(file);
                        if (rws == null || rws.Length == 0)
                            return file;

                        StripClumpCollisionExtensions(rws);

                        return exportSections(rws, version.Value);
                    }
                    catch (Exception)
                    {
                        return file;
                    }
                });
        }

        internal static void StripClumpCollisionExtensions(RWSection[] sections)
        {
            if (sections == null || sections.Length == 0)
                return;

            if (sections[0] is not Clump_0010 clump)
                return;

            var geometries = clump.geometryList?.geometryList;
            if (geometries == null)
                return;

            foreach (var geometry in geometries)
            {
                if (geometry?.geometryExtension?.extensionSectionList == null)
                    continue;

                geometry.geometryExtension.RemoveAll(ex => ex != null && ex.sectionIdentifier == RenderWareFile.Section.CollisionPLG);
            }
        }

        /// <summary>
        /// Checks for a renderware version mismatch. Assumes platform is the same since we only change the version, not converting the binary
        /// </summary>
        /// <param name="platform"></param>
        /// <param name="game"></param>
        /// <param name="type"></param>
        /// <param name="ver"></param>
        /// <returns></returns>
        public static bool IsVersionMismatch(Platform platform, GameVersion game, AssetType type, RWVersion? ver) =>
            IndustrialPark.Archives.RwVersionUtility.IsVersionMismatch(platform, game, type, ver);

    }
}
