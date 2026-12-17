using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using RenderWareFile;
using RenderWareFile.Sections;

namespace IndustrialPark.ArchiveEditors
{
    public partial class ChangeRWVersion : Form
    {
        public ChangeRWVersion(string assetName, byte[] data)
        {
            InitializeComponent();
            Text = assetName;
            labelCurVersion.Text = new RWVersion(BitConverter.ToInt32(data.Skip(8).Take(4).ToArray())).ToString();
        }

        public static byte[] ChangeVersion(string assetName, byte[] data, ref RWVersion? targetVersion, ref bool rememberForAll)
        {
            if (rememberForAll && targetVersion.HasValue)
            {
                return ModifyVersion(data, targetVersion.Value);
            }

            using (var dialog = new ChangeRWVersion(assetName, data))
            {
                if (dialog.ShowDialog() == DialogResult.OK)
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

        private static byte[] ModifyVersion(byte[] file, RWVersion? version)
        {
            if (version == null || version == RWVersion.Undefined)
                return file;

            ReadFileMethods.treatStuffAsByteArray = true;
            try
            {
                RWSection[] rws = ReadFileMethods.ReadRenderWareFile(file);

                if (rws[0] is Clump_0010 clump)
                    foreach (var gl in clump.geometryList.geometryList)
                        gl.geometryExtension.RemoveAll(ex => ex.sectionIdentifier == RenderWareFile.Section.CollisionPLG);

                return ReadFileMethods.ExportRenderWareFile(rws, version.Value);
            }
            finally
            {
                ReadFileMethods.treatStuffAsByteArray = false;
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
