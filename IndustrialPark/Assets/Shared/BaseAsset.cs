using HipHopFile;

namespace IndustrialPark.Assets
{
    public abstract class BaseAsset : Asset
    {
        public override string AssetInfoLinks => _links.Length.ToString();

        protected string ItemsString(int count, string name)
        {
            if (count == 1)
                return $"1 {name}";
            return $"{count} {name}s";
        }

        public BaseAssetType BaseAssetType { get; private set; }

        public ushort BaseFlags { get; set; }

        public bool EnabledOnStart
        {
            get => (BaseFlags & 1) != 0;
            set
            {
                if (value)
                    BaseFlags |= 1;
                else
                    BaseFlags &= ushort.MaxValue - 1;
            }
        }

        public bool StateIsPersistent
        {
            get => (BaseFlags & 2) != 0;
            set
            {
                if (value)
                    BaseFlags |= 2;
                else
                    BaseFlags &= ushort.MaxValue - 2;
            }
        }

        public bool UnknownAlwaysTrue
        {
            get => (BaseFlags & 4) != 0;
            set
            {
                if (value)
                    BaseFlags |= 4;
                else
                    BaseFlags &= ushort.MaxValue - 4;
            }
        }

        public bool VisibleDuringCutscenes
        {
            get => (BaseFlags & 8) != 0;
            set
            {
                if (value)
                    BaseFlags |= 8;
                else
                    BaseFlags &= ushort.MaxValue - 8;
            }
        }

        public bool ReceiveShadows
        {
            get => (BaseFlags & 16) != 0;
            set
            {
                if (value)
                    BaseFlags |= 16;
                else
                    BaseFlags &= ushort.MaxValue - 16;
            }
        }

        protected Link[] _links;
        internal Link[] RawLinks => _links;

        public Link[] Links
        {
            get => _links;
            set => _links = value;
        }

        protected virtual int linkStartPosition(long streamLength, int linkCount) =>
            (int)(streamLength - linkCount * Link.sizeOfStruct - (this is AssetPLYR && game != GameVersion.N100F ? 4 : 0));

        public BaseAsset(string assetName, AssetType assetType, BaseAssetType baseAssetType) : base(assetName, assetType)
        {
            BaseAssetType = baseAssetType;
            BaseFlags = 0x1D;
            _links = new Link[0];
        }

        public BaseAsset(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR)
        {
            int len = AHDR.data.Length > 0 ? AHDR.data.Length : (int)reader.BaseStream.Length;

            var startPosition = reader.BaseStream.Position;
            reader.BaseStream.Position += 0x4;

            BaseAssetType = (BaseAssetType)reader.ReadByte();
            byte LinkCount = reader.ReadByte();

            BaseFlags = reader.ReadUInt16();

            reader.BaseStream.Position = startPosition + linkStartPosition(len, LinkCount);

            _links = new Link[LinkCount];
            for (int i = 0; i < _links.Length; i++)
                _links[i] = new Link(reader, LinkType.Normal, game);

            reader.BaseStream.Position = startPosition + 8;
        }

        // meant for use with DUPC VIL only
        protected BaseAsset(EndianBinaryReader reader, GameVersion game) : base()
        {
            _game = game;
            assetID = reader.ReadUInt32();
            BaseAssetType = (BaseAssetType)reader.ReadByte();
            reader.ReadByte();
            BaseFlags = reader.ReadUInt16();
            _links = new Link[0];
        }

        public override void Serialize(EndianBinaryWriter writer)
        {
            writer.Write(assetID);
            writer.Write((byte)BaseAssetType);
            writer.Write((byte)_links.Length);
            writer.Write(BaseFlags);
        }

        protected void SerializeLinks(EndianBinaryWriter writer)
        {
            foreach (var l in _links)
                l.Serialize(LinkType.Normal, writer);
        }
    }
}