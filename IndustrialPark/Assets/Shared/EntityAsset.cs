using HipHopFile;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets.Colors;
using SharpDX;

namespace IndustrialPark.Assets
{
    public abstract class EntityAsset : BaseAsset, IPositionableAsset, IRotatableAsset, IScalableAsset, IAssetCopyPasteTransformation
    {
        public override string AssetInfo => HexUIntTypeConverter.StringFromAssetID(Model);

        protected const string categoryNameReferences = "\t\t\t\tEntity References";

        protected uint _model;
        [ValidReferenceRequired]
        public virtual AssetID Model
        {
            get => _model;
            set => _model = value;
        }

        public virtual AssetID Animation { get; set; }

        public AssetID Surface { get; set; }

        public FlagBitmask VisibilityFlags { get; set; } = ByteFlagsDescriptor(
            "Visible",
            "Stackable",
            null,
            null,
            null,
            null,
            "No Shadow");
        public AssetByte TypeFlag { get; set; }
        public FlagBitmask Flag0A { get; set; } = ByteFlagsDescriptor();
        public FlagBitmask SolidityFlags { get; set; } = ByteFlagsDescriptor(
            "Translucent On",
            "Precise Collision",
            null,
            "Grabbable",
            "Hittable",
            "Animate Collision",
            null,
            "Ledge Grab");

        protected const string categoryNamePlacement = "\t\tEntity Placement";

        protected Vector3 _position;
        internal Vector3 PositionVector => _position;

        public virtual AssetSingle PositionX
        {
            get => _position.X;
            set => _position.X = value;
        }
        public virtual AssetSingle PositionY
        {
            get => _position.Y;
            set => _position.Y = value;
        }
        public virtual AssetSingle PositionZ
        {
            get => _position.Z;
            set => _position.Z = value;
        }

        protected float _yaw;
        internal float YawRadians => _yaw;
        public AssetSingle Yaw
        {
            get => MathUtil.RadiansToDegrees(_yaw);
            set => _yaw = MathUtil.DegreesToRadians(value);
        }

        protected float _pitch;
        internal float PitchRadians => _pitch;
        public AssetSingle Pitch
        {
            get => MathUtil.RadiansToDegrees(_pitch);
            set => _pitch = MathUtil.DegreesToRadians(value);
        }

        protected float _roll;
        internal float RollRadians => _roll;
        public AssetSingle Roll
        {
            get => MathUtil.RadiansToDegrees(_roll);
            set => _roll = MathUtil.DegreesToRadians(value);
        }

        protected Vector3 _scale;
        internal Vector3 ScaleVector => _scale;

        public virtual AssetSingle ScaleX
        {
            get => _scale.X;
            set => _scale.X = value;
        }
        public virtual AssetSingle ScaleY
        {
            get => _scale.Y;
            set => _scale.Y = value;
        }
        public virtual AssetSingle ScaleZ
        {
            get => _scale.Z;
            set => _scale.Z = value;
        }

        protected Vector4 _color;
        internal Vector4 ColorVector => _color;

        public AssetSingle ColorRed
        {
            get => _color.X;
            set => _color.X = value;
        }
        public AssetSingle ColorGreen
        {
            get => _color.Y;
            set => _color.Y = value;
        }
        public AssetSingle ColorBlue
        {
            get => _color.Z;
            set => _color.Z = value;
        }
        public AssetSingle ColorAlpha
        {
            get => _color.W;
            set => _color.W = value;
        }
        public AssetColor ColorRGBA
        {
            get => AssetColor.FromVector4(ColorRed, ColorGreen, ColorBlue, ColorAlpha);
            set
            {
                ColorRed = value.R / 255f;
                ColorGreen = value.G / 255f;
                ColorBlue = value.B / 255f;
                ColorAlpha = value.A / 255f;
            }
        }

        public AssetSingle ColorAlphaSpeed { get; set; }

        public EntityAsset(string assetName, AssetType assetType, BaseAssetType baseAssetType, Vector3 position) : base(assetName, assetType, baseAssetType)
        {
            VisibilityFlags.FlagValueByte = 1;
            SolidityFlags.FlagValueByte = 2;
            _position = position;
            _scale = new Vector3(1f, 1f, 1f);
            _color = new Vector4(1f, 1f, 1f, 1f);
            ColorAlphaSpeed = 255f;
        }

        public EntityAsset(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, reader)
        {
            VisibilityFlags.FlagValueByte = reader.ReadByte();
            TypeFlag = reader.ReadByte();
            Flag0A.FlagValueByte = reader.ReadByte();
            SolidityFlags.FlagValueByte = reader.ReadByte();
            if (game == GameVersion.BFBB)
                reader.ReadInt32();
            Surface = reader.ReadUInt32();
            _yaw = reader.ReadSingle();
            _pitch = reader.ReadSingle();
            _roll = reader.ReadSingle();
            _position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            _scale = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            _color = new Vector4(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            ColorAlphaSpeed = reader.ReadSingle();
            _model = reader.ReadUInt32();
            Animation = reader.ReadUInt32();
        }

        // meant for use with DUPC VIL only
        protected EntityAsset(EndianBinaryReader reader, GameVersion game) : base(reader, game)
        {
            VisibilityFlags.FlagValueByte = reader.ReadByte();
            TypeFlag = reader.ReadByte();
            Flag0A.FlagValueByte = reader.ReadByte();
            SolidityFlags.FlagValueByte = reader.ReadByte();
            if (game == GameVersion.BFBB)
                reader.ReadInt32();
            Surface = reader.ReadUInt32();
            _yaw = reader.ReadSingle();
            _pitch = reader.ReadSingle();
            _roll = reader.ReadSingle();
            _position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            _scale = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            _color = new Vector4(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            ColorAlphaSpeed = reader.ReadSingle();
            _model = reader.ReadUInt32();
            Animation = reader.ReadUInt32();
        }

        public override void Serialize(EndianBinaryWriter writer)
        {
            base.Serialize(writer);
            writer.Write(VisibilityFlags.FlagValueByte);
            writer.Write(TypeFlag);
            writer.Write(Flag0A.FlagValueByte);
            writer.Write(SolidityFlags.FlagValueByte);
            if (game == GameVersion.BFBB)
                writer.Write(0);
            writer.Write(Surface);
            writer.Write(_yaw);
            writer.Write(_pitch);
            writer.Write(_roll);
            writer.Write(_position.X);
            writer.Write(_position.Y);
            writer.Write(_position.Z);
            writer.Write(_scale.X);
            writer.Write(_scale.Y);
            writer.Write(_scale.Z);
            writer.Write(_color.X);
            writer.Write(_color.Y);
            writer.Write(_color.Z);
            writer.Write(_color.W);
            writer.Write(ColorAlphaSpeed);
            writer.Write(_model);
            writer.Write(Animation);
        }

        public abstract bool DontRender { get; }

        public static bool movementPreview
        {
            get => EntityRenderAdapter.MovementPreview;
            set => EntityRenderAdapter.MovementPreview = value;
        }

        public void ApplyBakeRotation()
        {
            var newValue = ArchiveModelTransformer.ApplyBakeRotation(_model, _yaw, _pitch, _roll);
            if (newValue != _model)
            {
                _model = newValue;
                _yaw = 0;
                _pitch = 0;
                _roll = 0;
            }
        }

        public void ApplyBakeScale()
        {
            var newValue = ArchiveModelTransformer.ApplyBakeScale(assetName, _model, _scale);
            if (newValue != _model)
            {
                _model = newValue;
                _scale = new Vector3(1f, 1f, 1f);
            }
        }

        public virtual AssetTransformation GetTransformation() => new AssetTransformation()
        {
            _positionX = _position.X,
            _positionY = _position.Y,
            _positionZ = _position.Z,
            _yaw = _yaw,
            _pitch = _pitch,
            _roll = _roll,
            _scaleX = _scale.X,
            _scaleY = _scale.Y,
            _scaleZ = _scale.Z,
        };

        public virtual void SetTransformation(AssetTransformation transformation)
        {
            _position.X = transformation._positionX;
            _position.Y = transformation._positionY;
            _position.Z = transformation._positionZ;
            _yaw = transformation._yaw;
            _pitch = transformation._pitch;
            _roll = transformation._roll;
            if (assetType != AssetType.Player && assetType != AssetType.Pickup)
            {
                _scale.X = transformation._scaleX;
                _scale.Y = transformation._scaleY;
                _scale.Z = transformation._scaleZ;
            }
        }
    }
}