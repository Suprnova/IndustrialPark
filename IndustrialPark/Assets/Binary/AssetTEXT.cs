using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Assets
{
    public class AssetTEXT : Asset
    {
        public override string AssetInfo => Text;

        public string Text { get; set; }

        public AssetTEXT(string assetName) : base(assetName, AssetType.Text)
        {
            Text = "";
        }

        public AssetTEXT(AssetRecord record, EndianReader reader) : base(record)
        {
            var length = reader.ReadInt32();
            Text = reader.ReadString(length);
        }

        public override void Serialize(EndianWriter writer)
        {
            writer.Write(Text.Length);
            writer.WriteRawString(Text);

            if (Text.Length == 0 || writer.BaseStream.Length % 4 != 0 || (writer.BaseStream.Length % 4 == 0 && Text[Text.Length - 1] != '\0'))
                do
                    writer.Write((byte)0);
                while (writer.BaseStream.Length % 4 != 0);
        }

        public override bool HasReference(uint assetID) =>
            AssetNamesInText.Any(s => BKDRHash.Calculate(s ?? "") == assetID || BKDRHash.Calculate(s + ".RW3") == assetID) ||
            base.HasReference(assetID);

        public override void Verify(IAssetVerificationService verificationService, List<string> result)
        {
            base.Verify(verificationService, result);

            var service = verificationService ?? AssetServices.VerificationService;
            foreach (string s in AssetNamesInText)
                if (!(service.AssetExists(new AssetID(s)) || service.AssetExists(new AssetID(s + ".RW3"))))
                    result.Add("No open archive contains asset " + s + ", which is referenced in this asset.");
        }

        public override List<uint> GetHierarchy()
        {
            var result = base.GetHierarchy();
            result.AddRange(AssetNamesInText.Select(s => BKDRHash.Calculate(s + ".RW3")));
            result.AddRange(AssetNamesInText.Select(s => BKDRHash.Calculate(s ?? "")));
            return result;
        }

        private IReadOnlyList<string> AssetNamesInText => TextMarkupReferenceParser.ExtractAssetNames(Text);
    }
}