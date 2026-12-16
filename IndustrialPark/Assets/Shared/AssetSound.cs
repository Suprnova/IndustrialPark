using HipHopFile;

namespace IndustrialPark.Assets
{
    public class AssetSound : AssetWithData
    {
        public override string AssetInfo => $"{fileType} {base.AssetInfo}";

        private string fileType;

        private void SetFileType(GameVersion game, Platform? platform)
        {
            switch (platform)
            {
                case Platform.GameCube:
                    if (game >= GameVersion.Incredibles)
                        fileType = "GameCube FSB3 ";
                    else
                        fileType = "GameCube DSP ";
                    break;
                case Platform.Xbox:
                    fileType = "Xbox WAV ";
                    break;
                case Platform.PlayStation2:
                    fileType = "PS2 VAG ";
                    break;
                default:
                    fileType = "Unknown ";
                    break;
            }
        }

        public AssetSound(string assetName, AssetType assetType, GameVersion game, Platform platform, byte[] data) : base(assetName, assetType, data)
        {
            SetFileType(game, platform);
        }

        public AssetSound(Section_AHDR AHDR) : base(AHDR)
        {
            SetFileType(game, Archives.Mappers.HipHopFileEnumMapper.FromHipHop(AHDR.Platform));
        }
    }
}