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
using HipHopFile;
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
        public static bool IsVersionMismatch(Platform platform, GameVersion game, AssetType type, RWVersion? ver)
        {
            if (ver == null || ver == RWVersion.Undefined) return false;

            if (type == AssetType.Texture || type == AssetType.StreamingTexture)
            {
                switch (platform)
                {
                    case Platform.GameCube when game >= GameVersion.Incredibles && ver < (3, 5):
                    case Platform.GameCube when game == GameVersion.BFBB && !ver.Value.InRange((3, 4, 0, 3), (3, 5)):
                    case Platform.GameCube when game == GameVersion.N100F && ver != (3, 3, 0, 2):
                    case Platform.PlayStation2 when game == GameVersion.N100F && ver != (3, 1):
                    case Platform.PlayStation2 when game == GameVersion.ROTU && ver < (3, 7, 0, 2):
                    case Platform.PlayStation2 when game >= GameVersion.BFBB && game < GameVersion.ROTU && ver != (3, 5):
                    case Platform.Xbox when game == GameVersion.N100F && ver != (3, 4, 0, 5):
                    case Platform.Xbox when game == GameVersion.BFBB && ver != (3, 5):
                    case Platform.Xbox when game >= GameVersion.Incredibles && ver < (3, 5):
                        return true;
                    default:
                        return false;
                }
            }
            else if (type == AssetType.Model || type == AssetType.JSP)
            {
                switch (platform)
                {
                    case Platform.GameCube when game >= GameVersion.Incredibles && ver < (3, 5):
                    case Platform.GameCube when game == GameVersion.BFBB && !ver.Value.InRange((3, 4, 0, 2), (3, 5)):
                        return true;
                    default:
                        return false; // Havent tested everything else
                }
            }
            return false;

        }

    }
}
