using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public enum ConditionalOperation
    {
        EQUAL_TO = 0,
        GREATER_THAN = 1,
        LESS_THAN = 2,
        GREATER_THAN_OR_EQUAL_TO = 3,
        LESS_THAN_OR_EQUAL_TO = 4,
        NOT_EQUAL_TO = 5
    }

    public enum ConditionalVariableBFBB : uint
    {
        SoundMode = 0x29600EB0,
        MusicVolume = 0x84D4A26D,
        SFXVolume = 0x1E0EEB55,
        MemoryCardAvailable = 0x42453758,
        IsVibrationOn = 0x3B93C93F,
        LetterOfScene = 0x704D04A9,
        Room = 0x0B11B427,
        CurrentLevelCollectable = 0x9653DA31,
        PatSocks = 0x18249056,
        TotalPatsSocks = 0xD1FEEEE2,
        ShinyObjects = 0xD6FCCFE7,
        GoldenSpatulas = 0xC7E0F71C,
        CurrentDate = 0x9482683D,
        CurrentHour = 0x950F49B7,
        CurrentMinute = 0xBD2884E7,
        CounterValue = 0x4329EFFD,
        IsEnabled = 0xA6956B3F,
        IsVisible = 0x1E42996C
    }

    public enum ConditionalVariableTSSM : uint
    {
        SoundMode = 0x29600EB0,
        MusicVolume = 0x84D4A26D,
        SFXVolume = 0x1E0EEB55,
        MemoryCardAvailable = 0x42453758,
        IsVibrationOn = 0x3B93C93F,
        AreSubtitlesEnabled = 0xD1A7DE2C,
        LetterOfScene = 0x704D04A9,
        Room = 0x0B11B427,
        CurrentDate = 0x9482683D,
        CurrentHour = 0x950F49B7,
        CurrentMinute = 0xBD2884E7,
        CounterValue = 0x4329EFFD,
        IsEnabled = 0xA6956B3F,
        IsVisible = 0x1E42996C,
        TimerSecondsLeft = 0x6897B48B,
        TimerMillisecondsLeft = 0xF4FE2282,
        IsMNUS = 0x649FA12A,
        DemoType = 0x0B9F22CF,
        GoofyGooberTokens = 0x43DD1E00,
        ManlinessPoints = 0xD8A29291,
        LevelTreasureChests = 0xFE31C583,
        PlayerCurrentHealth = 0x25CD9F4A,
        IsReferenceNULL = 0x1F5BAA4D,
        AlwaysPortal = 0x5B85F809
    }

    public enum ConditionalVariableIncredibles : uint
    {
        SoundMode = 0x29600EB0,
        MusicVolume = 0x84D4A26D,
        SFXVolume = 0x1E0EEB55,
        MemoryCardAvailable = 0x42453758,
        VibrationIsOn = 0x3B93C93F,
        SubtitlesAreEnabled = 0xD1A7DE2C,
        LetterOfScene = 0x704D04A9,
        Room = 0x0B11B427,
        CurrentDate = 0x9482683D,
        CurrentHour = 0x950F49B7,
        CurrentMinute = 0xBD2884E7,
        CounterValue = 0x4329EFFD,
        IsEnabled = 0xA6956B3F,
        IsVisible = 0x1E42996C,
        TimerSecondsLeft = 0x6897B48B,
        TimerMillisecondsLeft = 0xF4FE2282,
        IsMNUS = 0x649FA12A,
        DemoType = 0x0B9F22CF,
        IsReferenceNULL = 0x1F5BAA4D,
        HitCheckpoints = 0x92D98D42,
        TotalCheckpoints = 0x37672DA7,
        TypeofPauseScreen = 0xFF9C67E9,
        UserPressYes = 0xB073B8AE,
        UserPressNo = 0x5D9F1817,
        UserPressBack = 0xEC46B2A1,
        GoStraightToMainMenu = 0x4698E733,
        PlayerType = 0x677D048D,
        IsSignedIn = 0x8B075E11,
        FriendRequestReceived = 0xE869B4AC,
        GameInviteReceived = 0x851982A6,
        ShowEnglishVideos = 0xEC21645F,
    }

    public enum ConditionalVariableROTU : uint
    {
        SoundMode = 0x29600EB0,
        MusicVolume = 0x84D4A26D,
        SFXVolume = 0x1E0EEB55,
        MemoryCardAvailable = 0x42453758,
        VibrationisonPlayer1 = 0x622827FB,
        Subtitlesareenabled = 0xD1A7DE2C,
        LetterOfScene = 0x704D04A9,
        Room = 0x0B11B427,
        CurrentDate = 0x9482683D,
        CurrentHour = 0x950F49B7,
        CurrentMinute = 0xBD2884E7,
        CounterValue = 0x4329EFFD,
        IsEnabled = 0xA6956B3F,
        IsVisible = 0x1E42996C,
        TimerSecondsLeft = 0x6897B48B,
        TimerMillisecondsLeft = 0xF4FE2282,
        IsMNUS = 0x649FA12A,
        DemoType = 0x0B9F22CF,
        IsReferenceNULL = 0x1F5BAA4D,
        HitCheckpoints = 0x92D98D42,
        TotalCheckpoints = 0x37672DA7,
        TypeofPauseScreen = 0xFF9C67E9,
        UserPressYes = 0xB073B8AE,
        UserPressNo = 0x5D9F1817,
        UserPressBack = 0xEC46B2A1,
        GoStraightToMainMenu = 0x4698E733,
        PlayerType = 0x677D048D,
        IsSignedIn = 0x8B075E11,
        FriendRequestReceived = 0xE869B4AC,
        GameInviteReceived = 0x851982A6,
        ShowEnglishVideos = 0xEC21645F,
        IsSceneUnlocked = 0xF3EDAAAA,
        IsSceneCompleted = 0xA307D09E,
        ShowHints = 0x9AAE2986,
        UpgradeMrIHealth = 0x24F7A6F0,
        UpgradeMrINuke = 0xD0D53495,
        UpgradeMrIMelee = 0xC9679B8C,
        UpgradeMrIThrow = 0x44B017FA,
        UpgradeMrISlam = 0xD17E5835,
        UpgradeFroHealth = 0x267BBD7D,
        UpgradeFroNuke = 0x7226B8FA,
        UpgradeFroMelee = 0x561E5B3B,
        UpgradeFroFreezeRay = 0x106EC5CE,
        UpgradeFroIceGlide = 0x8E41C5CB,
        IsOnePlayer = 0x63F93285,
        IsMrIAIHelper = 0x9F57C7BA,
        IsFrozoneAIHelper = 0x273B5B1B,
        IsHelperLooseFollow = 0x293FD7FB,
        IsHelperCloseFollow = 0x5FB4D5AD,
        IsHelperGuard = 0xBA0E1FAD,
        IsPAL = 0x6E0A67CD,
        VibrationisonPlayer2 = 0x622827FC,
        ShouldShowBonusOption = 0x4B520B7C,
        IsLanguageUS = 0x63A4F008,
        IsLanguageUK = 0x63A4F000,
        IsLanguageDE = 0x63A4E747,
        IsLanguageJP = 0x63A4EA64,
        IsLanguageKR = 0x63A4EAE9,
        IsLanguageRU = 0x63A4EE81,
        IsLanguageES = 0x63A4E7D8,
        IsLanguageIT = 0x63A4E9E5,
        IsLanguageFR = 0x63A4E85A,
    }

    public class AssetCOND : BaseAsset
    {
        private static string OperationShort(ConditionalOperation op)
        {
            switch (op)
            {
                case ConditionalOperation.EQUAL_TO:
                    return "=";
                case ConditionalOperation.GREATER_THAN:
                    return ">";
                case ConditionalOperation.LESS_THAN:
                    return "<";
                case ConditionalOperation.GREATER_THAN_OR_EQUAL_TO:
                    return ">=";
                case ConditionalOperation.LESS_THAN_OR_EQUAL_TO:
                    return "<=";
                case ConditionalOperation.NOT_EQUAL_TO:
                    return "!=";
            }
            return "";
        }

        private const string catName = "Conditional";

        public override string AssetInfo
        {
            get
            {
                string result;
                if (game == GameVersion.N100F)
                    result = Conditional_Scooby.ToString();
                else if (game == GameVersion.BFBB)
                    result = Conditional_BFBB.ToString();
                else if (Enum.IsDefined(typeof(ConditionalVariableTSSM), (uint)ConditionalVariable_Hash))
                    result = Conditional_TSSM.ToString();
                else if (Enum.IsDefined(typeof(ConditionalVariableIncredibles), (uint)ConditionalVariable_Hash))
                    result = Conditional_Incredibles.ToString();
                else if (Enum.IsDefined(typeof(ConditionalVariableROTU), (uint)ConditionalVariable_Hash))
                    result = Conditional_ROTU.ToString();
                else
                    result = ConditionalVariable_Hash.ToString();
                result += " " + OperationShort(Operation) + " " + EvaluationAmount.ToString();

                if (game != GameVersion.N100F && AssetUnderEvaluation != 0)
                    result += " on " + HexUIntTypeConverter.StringFromAssetID(AssetUnderEvaluation);

                return result;
            }
        }

        [Category(catName), DisplayName("Conditional (Hash)"), IgnoreVerification, IgnoreReferenceDisplay]
        public AssetID ConditionalVariable_Hash { get; set; }
        [Category(catName), DisplayName("Conditional (Scooby)")]
        public ConditionalVariableScooby Conditional_Scooby
        {
            get => (ConditionalVariableScooby)(uint)ConditionalVariable_Hash;
            set => ConditionalVariable_Hash = (uint)value;
        }
        [Category(catName), DisplayName("Conditional (BFBB)")]
        public ConditionalVariableBFBB Conditional_BFBB
        {
            get => (ConditionalVariableBFBB)(uint)ConditionalVariable_Hash;
            set => ConditionalVariable_Hash = (uint)value;
        }
        [Category(catName), DisplayName("Conditional (TSSM)")]
        public ConditionalVariableTSSM Conditional_TSSM
        {
            get => (ConditionalVariableTSSM)(uint)ConditionalVariable_Hash;
            set => ConditionalVariable_Hash = (uint)value;
        }
        [Category(catName), DisplayName("Conditional (Incredibles)")]
        public ConditionalVariableIncredibles Conditional_Incredibles
        {
            get => (ConditionalVariableIncredibles)(uint)ConditionalVariable_Hash;
            set => ConditionalVariable_Hash = (uint)value;
        }
        [Category(catName), DisplayName("Conditional (ROTU)")]
        public ConditionalVariableROTU Conditional_ROTU
        {
            get => (ConditionalVariableROTU)(uint)ConditionalVariable_Hash;
            set => ConditionalVariable_Hash = (uint)value;
        }
        [Category(catName)]
        public ConditionalOperation Operation { get; set; }
        [Category(catName)]
        public int EvaluationAmount { get; set; }
        [Category(catName)]
        public AssetID AssetUnderEvaluation { get; set; }

        public AssetCOND(string assetName) : base(assetName, AssetType.Conditional, BaseAssetType.Cond)
        {
        }

        public AssetCOND(AssetRecord record, EndianReader reader) : base(record, reader)
        {
            EvaluationAmount = reader.ReadInt32();
            ConditionalVariable_Hash = reader.ReadUInt32();
            Operation = (ConditionalOperation)reader.ReadUInt32();
            if (game != GameVersion.N100F)
                AssetUnderEvaluation = reader.ReadUInt32();
        }

        public override void Serialize(EndianWriter writer)
        {
            base.Serialize(writer);
            writer.Write(EvaluationAmount);
            writer.Write(ConditionalVariable_Hash);
            writer.Write((uint)Operation);
            if (game != GameVersion.N100F)
                writer.Write(AssetUnderEvaluation);
            SerializeLinks(writer);
        }

        public override void Verify(IAssetVerificationService verificationService, List<string> result)
        {
            base.Verify(verificationService, result);

            if ((int)Operation > 6)
                result.Add("Unknown operation type: " + Operation.ToString());
            if (ConditionalVariable_Hash == 0)
                result.Add("Conditional variable set to 0");
        }

        public override void SetDynamicProperties(DynamicTypeDescriptor dt)
        {
            if (game == GameVersion.N100F)
                dt.RemoveProperty("AssetUnderEvaluation");
            else
                dt.RemoveProperty("Conditional_Scooby");

            if (game != GameVersion.BFBB)
                dt.RemoveProperty("Conditional_BFBB");

            if (game < GameVersion.Incredibles)
            {
                dt.RemoveProperty("Conditional_TSSM");
                dt.RemoveProperty("Conditional_Incredibles");
                dt.RemoveProperty("Conditional_ROTU");
            }

            base.SetDynamicProperties(dt);
        }
    }
}