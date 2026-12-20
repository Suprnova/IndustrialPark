using DiscordRPC;
using SharpDX;
using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public enum MotionType : byte
    {
        ExtendRetract = 0,
        Orbit = 1,
        Spline = 2,
        MovePoint = 3,
        Mechanism = 4,
        Pendulum = 5,
        Other = 6,
    }

    public enum CurrentMovementAction
    {
        StartWait,
        Going,
        EndWait,
        GoingBack
    }

    public class Motion : GenericAssetDataContainer
    {
        [Browsable(false)]
        public MotionType Type { get; set; }
        [Description("Allows the entity to tilt as it follows a curve")]
        public bool UseBanking { get; set; }
        public FlagBitmask MotionFlags { get; set; } = ShortFlagsDescriptor(
            "Face movement direction",
            null,
            "Don't start moving");

        public Motion(GameVersion game, MotionType type)
        {
            _game = game;
            Type = type;
        }

        public Motion(EndianReader reader, GameVersion game) : this(game, (MotionType)reader.ReadByte())
        {
            UseBanking = reader.ReadByte() != 0;
            MotionFlags.FlagValueShort = reader.ReadUInt16();
        }

        public override void Serialize(EndianWriter writer)
        {
            writer.Write((byte)Type);
            writer.Write((byte)(UseBanking ? 1 : 0));
            writer.Write(MotionFlags.FlagValueShort);
        }

        private protected readonly MotionPreviewEvaluator previewEvaluator = new();

        /// <summary>
        /// Time since the movement started, in 60 fps frames (the game's frame rate). Advanced by real time, so the preview plays at the same speed at any frame rate.
        /// </summary>
        protected double LocalFrameCounter
        {
            get => previewEvaluator.LocalFrameCounter;
            set => previewEvaluator.LocalFrameCounter = value;
        }

        public virtual void Reset()
        {
            previewEvaluator.Reset();
        }

        public virtual void Reset(IArchiveContext archiveContext)
        {
            Reset();
        }

        /// <param name="frames">Time since the previous update, in 60 fps frames</param>
        public virtual void Update(double frames)
        {
            previewEvaluator.Update(frames);
        }

        /// <summary>
        /// Starts a looping movement over, keeping the time that passed beyond the end of the loop so each loop lasts the same time at any frame rate
        /// </summary>
        protected void RestartLoop(float loopLength)
        {
            previewEvaluator.RestartLoop(loopLength);
        }

        public virtual Matrix PlatLocalTranslation()
        {
            return previewEvaluator.PlatLocalTranslation();
        }

        public virtual Matrix PlatLocalRotation()
        {
            return previewEvaluator.PlatLocalRotation();
        }

        public override string ToString()
        {
            return Type.ToString();
        }
    }

    public class Motion_ExtendRetract : Motion
    {
        private const string Note = "Note: for Movement Preview to work correctly, RetractPosition must be the same as Position (X, Y, Z)";

        [Description(Note)]
        public AssetSingle RetractPositionX { get; set; }
        [Description(Note)]
        public AssetSingle RetractPositionY { get; set; }
        [Description(Note)]
        public AssetSingle RetractPositionZ { get; set; }
        public AssetSingle ExtendDeltaPositionX { get; set; }
        public AssetSingle ExtendDeltaPositionY { get; set; }
        public AssetSingle ExtendDeltaPositionZ { get; set; }
        public AssetSingle ExtendTime { get; set; }
        public AssetSingle ExtendWaitTime { get; set; }
        public AssetSingle RetractTime { get; set; }
        public AssetSingle RetractWaitTime { get; set; }

        public Motion_ExtendRetract(GameVersion game) : base(game, MotionType.ExtendRetract) { }

        public Motion_ExtendRetract(EndianReader reader, GameVersion game) : base(reader, game)
        {
            RetractPositionX = reader.ReadSingle();
            RetractPositionY = reader.ReadSingle();
            RetractPositionZ = reader.ReadSingle();
            ExtendDeltaPositionX = reader.ReadSingle();
            ExtendDeltaPositionY = reader.ReadSingle();
            ExtendDeltaPositionZ = reader.ReadSingle();
            ExtendTime = reader.ReadSingle();
            ExtendWaitTime = reader.ReadSingle();
            RetractTime = reader.ReadSingle();
            RetractWaitTime = reader.ReadSingle();
        }

        public override void Serialize(EndianWriter writer)
        {
            base.Serialize(writer);
            writer.Write(RetractPositionX);
            writer.Write(RetractPositionY);
            writer.Write(RetractPositionZ);
            writer.Write(ExtendDeltaPositionX);
            writer.Write(ExtendDeltaPositionY);
            writer.Write(ExtendDeltaPositionZ);
            writer.Write(ExtendTime);
            writer.Write(ExtendWaitTime);
            writer.Write(RetractTime);
            writer.Write(RetractWaitTime);
        }

        public override void Reset()
        {
            previewEvaluator.ConfigureExtendRetract(
                new Vector3(RetractPositionX, RetractPositionY, RetractPositionZ),
                new Vector3(ExtendDeltaPositionX, ExtendDeltaPositionY, ExtendDeltaPositionZ),
                ExtendTime,
                ExtendWaitTime,
                RetractTime,
                RetractWaitTime);
            base.Reset();
        }

        public override Matrix PlatLocalTranslation()
        {
            return previewEvaluator.PlatLocalTranslation();
        }
    }

    public class Motion_Orbit : Motion
    {
        private bool orbitConfigured;
        private int configuredWidthBits;
        private int configuredHeightBits;
        private int configuredPeriodBits;

        public AssetSingle CenterX { get; set; }
        public AssetSingle CenterY { get; set; }
        public AssetSingle CenterZ { get; set; }
        public AssetSingle Width { get; set; }
        public AssetSingle Height { get; set; }
        public AssetSingle Period { get; set; }

        public Motion_Orbit(GameVersion game) : base(game, MotionType.Orbit) { }
        public Motion_Orbit(EndianReader reader, GameVersion game) : base(reader, game)
        {
            CenterX = reader.ReadSingle();
            CenterY = reader.ReadSingle();
            CenterZ = reader.ReadSingle();
            Width = reader.ReadSingle();
            Height = reader.ReadSingle();
            Period = reader.ReadSingle();
        }

        public override void Serialize(EndianWriter writer)
        {
            base.Serialize(writer);
            writer.Write(CenterX);
            writer.Write(CenterY);
            writer.Write(CenterZ);
            writer.Write(Width);
            writer.Write(Height);
            writer.Write(Period);
        }

        private void EnsureOrbitConfigured()
        {
            float width = Width;
            float height = Height;
            float period = Period;
            int widthBits = BitConverter.SingleToInt32Bits(width);
            int heightBits = BitConverter.SingleToInt32Bits(height);
            int periodBits = BitConverter.SingleToInt32Bits(period);
            if (!orbitConfigured ||
                configuredWidthBits != widthBits ||
                configuredHeightBits != heightBits ||
                configuredPeriodBits != periodBits)
            {
                previewEvaluator.ConfigureOrbit(width, height, period);
                configuredWidthBits = widthBits;
                configuredHeightBits = heightBits;
                configuredPeriodBits = periodBits;
                orbitConfigured = true;
            }
        }

        public override void Reset()
        {
            float width = Width;
            float height = Height;
            float period = Period;
            previewEvaluator.ConfigureOrbit(width, height, period);
            configuredWidthBits = BitConverter.SingleToInt32Bits(width);
            configuredHeightBits = BitConverter.SingleToInt32Bits(height);
            configuredPeriodBits = BitConverter.SingleToInt32Bits(period);
            orbitConfigured = true;
            base.Reset();
        }

        public override Matrix PlatLocalTranslation()
        {
            EnsureOrbitConfigured();
            return previewEvaluator.PlatLocalTranslation();
        }
    }

    public class Motion_Spline : Motion
    {
        public int SplineID { get; set; }
        public AssetSingle Speed { get; set; }
        public AssetSingle LeanModifier { get; set; }

        public Motion_Spline(GameVersion game) : base(game, MotionType.Spline)
        {
            _game = game;
        }

        public Motion_Spline(EndianReader reader, GameVersion game) : base(reader, game)
        {
            _game = game;

            SplineID = reader.ReadInt32();
            if (game >= GameVersion.Incredibles)
            {
                Speed = reader.ReadSingle();
                LeanModifier = reader.ReadSingle();
            }
        }

        public override void Serialize(EndianWriter writer)
        {
            base.Serialize(writer);
            writer.Write(SplineID);
            if (game >= GameVersion.Incredibles)
            {
                writer.Write(Speed);
                writer.Write(LeanModifier);
            }
        }

        public override void SetDynamicProperties(DynamicTypeDescriptor dt)
        {
            if (game < GameVersion.Incredibles)
            {
                dt.RemoveProperty("Speed");
                dt.RemoveProperty("LeanModifier");
            }
            base.SetDynamicProperties(dt);
        }
    }

    public class Motion_MovePoint : Motion
    {
        public FlagBitmask MovePointFlags { get; set; } = IntFlagsDescriptor(
            "Stop on arrival");
        [ValidReferenceRequired]
        public AssetID MovePoint { get; set; }
        public AssetSingle Speed { get; set; }

        public Motion_MovePoint(GameVersion game, Vector3 initialPosition) : base(game, MotionType.MovePoint)
        {
            this.initialPosition = initialPosition;

            MovePoint = 0;
        }

        public Motion_MovePoint(EndianReader reader, GameVersion game, Vector3 initialPosition) : base(reader, game)
        {
            this.initialPosition = initialPosition;

            MovePointFlags.FlagValueInt = reader.ReadUInt32();
            MovePoint = reader.ReadUInt32();
            Speed = reader.ReadSingle();
        }

        public override void Serialize(EndianWriter writer)
        {
            base.Serialize(writer);
            writer.Write(MovePointFlags.FlagValueInt);
            writer.Write(MovePoint);
            writer.Write(Speed);
        }

        private IArchiveContext _archiveContext;
        private Vector3 initialPosition;

        public override void Reset() => Reset(AssetServices.ArchiveContext);

        public override void Reset(IArchiveContext archiveContext)
        {
            _archiveContext = archiveContext ?? AssetServices.ArchiveContext;
            previewEvaluator.ConfigureMovePoint(MovePoint, Speed, initialPosition);
            previewEvaluator.Reset(_archiveContext);
        }

        private bool FindMVPT(uint assetID, out ResolvedMovePoint movePoint) =>
            MotionPreviewEvaluator.TryResolveMovePoint(_archiveContext ?? AssetServices.ArchiveContext, assetID, out movePoint);

        public override void Update(double frames)
        {
            previewEvaluator.Update(frames);
        }

        public override Matrix PlatLocalTranslation()
        {
            return previewEvaluator.PlatLocalTranslation();
        }

        public void SetInitialPosition(Vector3 position)
        {
            initialPosition = position;
            previewEvaluator.SetMovePointInitialPosition(position);
        }
    }

    public enum EMovementType : byte
    {
        Slide = 0,
        Rotate = 1,
        SlideAndRotate = 2,
        SlideThenRotate = 3,
        RotateThenSlide = 4,
        Scale = 5
    }

    public enum EMechanismFlags : byte
    {
        None = 0,
        ReturnToStart = 1,
        DontLoop = 2,
        ReturnToStartAndDontLoop = 3
    }

    public class Motion_Mechanism : Motion
    {
        public EMovementType MovementType { get; set; }
        public EMechanismFlags MovementLoopMode { get; set; }
        public Axis SlideAxis { get; set; }
        public AssetSingle SlideDistance { get; set; }
        public AssetSingle SlideTime { get; set; }
        public AssetSingle SlideAccelTime { get; set; }
        public AssetSingle SlideDecelTime { get; set; }
        public Axis RotateAxis { get; set; }
        public AssetSingle RotateDistance { get; set; }
        public AssetSingle RotateTime { get; set; }
        public AssetSingle RotateAccelTime { get; set; }
        public AssetSingle RotateDecelTime { get; set; }
        [Description("Delay after the forward movement")]
        public AssetSingle RetractDelay { get; set; }
        [Description("Delay after the reverse movement")]
        public AssetSingle PostRetractDelay { get; set; }
        public byte ScaleAxis { get; set; }
        public AssetSingle ScaleAmount { get; set; }
        public AssetSingle ScaleDuration { get; set; }

        public Motion_Mechanism(GameVersion game) : this(game, MotionType.Mechanism) { }
        public Motion_Mechanism(GameVersion game, MotionType motionType) : base(game, motionType) { }
        public Motion_Mechanism(EndianReader reader, GameVersion game) : base(reader, game)
        {
            MovementType = (EMovementType)reader.ReadByte();
            MovementLoopMode = (EMechanismFlags)reader.ReadByte();
            SlideAxis = (Axis)reader.ReadByte();
            RotateAxis = (Axis)reader.ReadByte();
            if (game >= GameVersion.Incredibles)
            {
                ScaleAxis = reader.ReadByte();
                reader.ReadByte();
                reader.ReadByte();
                reader.ReadByte();
            }
            SlideDistance = reader.ReadSingle();
            SlideTime = reader.ReadSingle();
            SlideAccelTime = reader.ReadSingle();
            SlideDecelTime = reader.ReadSingle();
            RotateDistance = reader.ReadSingle();
            RotateTime = reader.ReadSingle();
            RotateAccelTime = reader.ReadSingle();
            RotateDecelTime = reader.ReadSingle();
            RetractDelay = reader.ReadSingle();
            PostRetractDelay = reader.ReadSingle();
            if (game >= GameVersion.Incredibles)
            {
                ScaleAmount = reader.ReadSingle();
                ScaleDuration = reader.ReadSingle();
            }
        }

        public override void Serialize(EndianWriter writer)
        {
            base.Serialize(writer);
            writer.Write((byte)MovementType);
            writer.Write((byte)MovementLoopMode);
            writer.Write((byte)SlideAxis);
            writer.Write((byte)RotateAxis);
            if (game >= GameVersion.Incredibles)
            {
                writer.Write(ScaleAxis);
                writer.Write((byte)0);
                writer.Write((byte)0);
                writer.Write((byte)0);
            }
            writer.Write(SlideDistance);
            writer.Write(SlideTime);
            writer.Write(SlideAccelTime);
            writer.Write(SlideDecelTime);
            writer.Write(RotateDistance);
            writer.Write(RotateTime);
            writer.Write(RotateAccelTime);
            writer.Write(RotateDecelTime);
            writer.Write(RetractDelay);
            writer.Write(PostRetractDelay);
            if (game >= GameVersion.Incredibles)
            {
                writer.Write(ScaleAmount);
                writer.Write(ScaleDuration);
            }
        }

        public override void SetDynamicProperties(DynamicTypeDescriptor dt)
        {
            if (game < GameVersion.Incredibles)
            {
                dt.RemoveProperty("ScaleAxis");
                dt.RemoveProperty("ScaleAmount");
                dt.RemoveProperty("ScaleDuration");
            }
            base.SetDynamicProperties(dt);
        }

        public override void Reset()
        {
            previewEvaluator.ConfigureMechanism(
                MovementType,
                MovementLoopMode,
                SlideAxis,
                SlideDistance,
                SlideTime,
                SlideAccelTime,
                SlideDecelTime,
                RotateAxis,
                RotateDistance,
                RotateTime,
                RotateAccelTime,
                RotateDecelTime,
                RetractDelay,
                PostRetractDelay);
            base.Reset();
        }

        public override void Update(double frames)
        {
            previewEvaluator.Update(frames);
        }

        public override Matrix PlatLocalTranslation()
        {
            return previewEvaluator.PlatLocalTranslation();
        }

        public override Matrix PlatLocalRotation()
        {
            return previewEvaluator.PlatLocalRotation();
        }
    }

    public class Motion_Pendulum : Motion
    {
        public AssetByte PendulumFlags { get; set; }
        public AssetByte Plane { get; set; }
        public AssetSingle Length { get; set; }
        public AssetSingle Range
        {
            get => MathUtil.RadiansToDegrees(Range_Rad);
            set => Range_Rad = MathUtil.DegreesToRadians(value);
        }
        public AssetSingle Period { get; set; }
        public AssetSingle Phase
        {
            get => MathUtil.RadiansToDegrees(Phase_Rad);
            set => Phase_Rad = MathUtil.DegreesToRadians(value);
        }
        private AssetSingle Range_Rad;
        private AssetSingle Phase_Rad;

        public Motion_Pendulum(GameVersion game) : base(game, MotionType.Pendulum) { }
        public Motion_Pendulum(EndianReader reader, GameVersion game) : base(reader, game)
        {
            PendulumFlags = reader.ReadByte();
            Plane = reader.ReadByte();
            reader.ReadByte();
            reader.ReadByte();
            Length = reader.ReadSingle();
            Range_Rad = reader.ReadSingle();
            Period = reader.ReadSingle();
            Phase_Rad = reader.ReadSingle();
        }

        public override void Serialize(EndianWriter writer)
        {
            base.Serialize(writer);
            writer.Write(PendulumFlags);
            writer.Write(Plane);
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write(Length);
            writer.Write(Range_Rad);
            writer.Write(Period);
            writer.Write(Phase_Rad);
        }

        public override void Reset()
        {
            previewEvaluator.ConfigurePendulum(Length, Range_Rad, Period);
            base.Reset();
        }

        public override Matrix PlatLocalRotation()
        {
            return previewEvaluator.PlatLocalRotation();
        }
    }
}
