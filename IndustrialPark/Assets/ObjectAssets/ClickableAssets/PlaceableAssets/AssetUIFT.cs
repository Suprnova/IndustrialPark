using HipHopFile;
using IndustrialPark.Assets.Colors;
using SharpDX;
using SharpDX.Direct3D11;
using System.ComponentModel;
using System.Drawing;

namespace IndustrialPark.Assets
{
    public class AssetUIFT : AssetUI, IGpuResourceOwner
    {
        private const string categoryName = "User Interface Font";

        [Category(categoryName)]
        public FlagBitmask UIFontFlags { get; set; } = ShortFlagsDescriptor(
              "Align Left",
              "Align Right",
              "Align Center",
              "Show Background");
        [Category(categoryName)]
        public byte UIFontMode { get; set; }
        [Category(categoryName)]
        public FontEnum FontID { get; set; }
        [Category(categoryName), ValidReferenceRequired]
        public AssetID Text { get; set; }
        [Category(categoryName)]
        public AssetColor BackgroundColor { get; set; }
        [Category(categoryName)]
        public AssetColor FontColor { get; set; }
        [Category(categoryName)]
        public short Padding_Top { get; set; }
        [Category(categoryName)]
        public short Padding_Bottom { get; set; }
        [Category(categoryName)]
        public short Padding_Left { get; set; }
        [Category(categoryName)]
        public short Padding_Right { get; set; }
        [Category(categoryName)]
        public short Spacing_Horizontal { get; set; }
        [Category(categoryName)]
        public short Spacing_Vertical { get; set; }
        [Category(categoryName)]
        public short Char_Width { get; set; }
        [Category(categoryName)]
        public short Char_Height { get; set; }
        [Category(categoryName)]
        public int MaxHeight { get; set; } // not in scooby

        public AssetUIFT(string assetName, Vector3 position) : base(assetName, AssetType.UIFont, BaseAssetType.UIFont, position)
        {
            BackgroundColor = new AssetColor(128, 128, 128, 128);
            FontColor = new AssetColor(255, 255, 255, 255);
            Padding_Top = 2;
            Padding_Bottom = 2;
            Padding_Left = 2;
            Padding_Right = 2;
            Spacing_Horizontal = 24;
            Spacing_Vertical = 24;
            Char_Width = 24;
            Char_Height = 24;
        }

        public AssetUIFT(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, reader)
        {
            reader.BaseStream.Position = game == GameVersion.BFBB ? 0x80 : 0x7C;

            UIFontFlags.FlagValueShort = reader.ReadUInt16();
            UIFontMode = reader.ReadByte();
            FontID = (FontEnum)reader.ReadByte();
            Text = reader.ReadUInt32();
            BackgroundColor = reader.ReadColor();
            FontColor = reader.ReadColor();
            Padding_Top = reader.ReadInt16();
            Padding_Bottom = reader.ReadInt16();
            Padding_Left = reader.ReadInt16();
            Padding_Right = reader.ReadInt16();
            Spacing_Horizontal = reader.ReadInt16();
            Spacing_Vertical = reader.ReadInt16();
            Char_Width = reader.ReadInt16();
            Char_Height = reader.ReadInt16();
            if (game != GameVersion.N100F)
                MaxHeight = reader.ReadInt32();
        }

        public override void Serialize(EndianBinaryWriter writer)
        {
            SerializeUI(writer);
            writer.Write(UIFontFlags.FlagValueShort);
            writer.Write(UIFontMode);
            writer.Write((byte)FontID);
            writer.Write(Text);
            writer.Write(BackgroundColor);
            writer.Write(FontColor);
            writer.Write(Padding_Top);
            writer.Write(Padding_Bottom);
            writer.Write(Padding_Left);
            writer.Write(Padding_Right);
            writer.Write(Spacing_Horizontal);
            writer.Write(Spacing_Vertical);
            writer.Write(Char_Width);
            writer.Write(Char_Height);
            if (game != GameVersion.N100F)
                writer.Write(MaxHeight);
            SerializeLinks(writer);
        }

        public static new bool dontRender = false;

        public override bool DontRender => dontRender;

        public void ReleaseGpuResources()
        {
        }

        public void RebuildGpuResources(SharpRenderer renderer)
        {
        }
    }
}