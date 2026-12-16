using HipHopFile;
using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public class DynaInteractionLift : AssetDYNA
    {
        private const string dynaCategoryName = "interaction:Lift";
        public override string TypeString => dynaCategoryName;

        protected override short constVersion => 1;

        [Category(dynaCategoryName)]
        public AssetID ForwardScript { get; set; }
        [Category(dynaCategoryName)]
        public AssetID BackwardScript { get; set; }
        [Category(dynaCategoryName)]
        public AssetID LiftObject { get; set; }
        [Category(dynaCategoryName)]
        public AssetID StandPointer { get; set; }
        [Category(dynaCategoryName)]
        public AssetSingle ButtonFreq { get; set; }
        [Category(dynaCategoryName)]
        public AssetID Rotu_PointerID { get; set; }
        [Category(dynaCategoryName)]
        public AssetSingle ProgressSpeed { get; set; }
        [Category(dynaCategoryName)]
        public AssetSingle SlipSpeed { get; set; }
        [Category(dynaCategoryName)]
        public AssetSingle FinalPos { get; set; }
        [Category(dynaCategoryName)]
        public AssetSingle TossSpeed { get; set; }
        [Category(dynaCategoryName)]
        public AssetSingle DropGravity { get; set; }
        [Category(dynaCategoryName)]
        public FlagBitmask LiftFlags { get; set; } = IntFlagsDescriptor();

        public DynaInteractionLift(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, DynamicKind.InteractionLift, reader)
        {
            ForwardScript = reader.ReadUInt32();
            BackwardScript = reader.ReadUInt32();
            LiftObject = reader.ReadUInt32();
            StandPointer = reader.ReadUInt32();
            if (game.IsIncrediblesOrTssm())
                ButtonFreq = reader.ReadSingle();
            else if (game == GameVersion.ROTU)
                Rotu_PointerID = reader.ReadUInt32();
            ProgressSpeed = reader.ReadSingle();
            SlipSpeed = reader.ReadSingle();
            FinalPos = reader.ReadSingle();
            TossSpeed = reader.ReadSingle();
            DropGravity = reader.ReadSingle();
            if (game.IsIncrediblesOrTssm())
                LiftFlags.FlagValueInt = reader.ReadUInt32();
        }

        protected override void SerializeDyna(EndianBinaryWriter writer)
        {

            writer.Write(ForwardScript);
            writer.Write(BackwardScript);
            writer.Write(LiftObject);
            writer.Write(StandPointer);
            if (game.IsIncrediblesOrTssm())
                writer.Write(ButtonFreq);
            else if (game == GameVersion.ROTU)
                writer.Write(Rotu_PointerID);
            writer.Write(ProgressSpeed);
            writer.Write(SlipSpeed);
            writer.Write(FinalPos);
            writer.Write(TossSpeed);
            writer.Write(DropGravity);
            if (game.IsIncrediblesOrTssm())
                writer.Write(LiftFlags.FlagValueInt);


        }
    }
}