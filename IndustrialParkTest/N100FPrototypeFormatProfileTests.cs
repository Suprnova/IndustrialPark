using EvilHop.Assets;
using EvilHop.Blocks;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using IndustrialPark.Undo;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Xunit;
using Archive = IndustrialPark.Archives.Archive;
using HipAssetType = HipHopFile.AssetType;
using HipGame = HipHopFile.Game;
using HipPlatform = HipHopFile.Platform;

namespace IndustrialParkTest;

public class N100FPrototypeFormatProfileTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "IndustrialParkN100FProtoTests_" + Guid.NewGuid().ToString("N"));

    public N100FPrototypeFormatProfileTests()
    {
        Directory.CreateDirectory(directory);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, true);
    }

    private static FormatProfile CreatePrototype2001Profile(Platform? platform = Platform.PlayStation2) =>
        Serializer.Create(GameVersion.N100F).Profile with
        {
            Platform = platform,
            StreamDataHasPaddingField = false,
            EntityHasExtendedFields = false,
            LinkHasExtendedFields = false,
            TriggerHasDirectionAndFlags = false,
            CameraHasExtendedFields = false,
            AnimationTableHasStateSpeed = false,
            EnvironmentHasExtendedFields = false,
            NPCHasExtendedFields = false,
        };

    private const string Foo2StartHex =
        "B2C244BC0300000001000000000000000000000000000000D1FC4542E28732429A2DA7420000803F0000803F0000803FD5F1E796";

    private const string Foo2Vil1Hex =
        "B856990B020000000109000000000000000000000000000085032744CB318C432F8D11440000803F0000803F0000803F3FABFB8F0000803F0000B4420000803F0000803F010001000100010001CD00000000000000003442CDCDCDCDCDCDCDCD0000803F0000803F0000803F0000803F0000803F0000803FCDCDCDCD";

    private const string Foo2Item1Hex =
        "FAACBC0C0A00000003590000000000000000000000000000D8182E44695E8B43389B13440000803F0000803F0000803F52F977DF59F58F4600000000";

    private const string Foo2Item2Hex =
        "FBACBC0C0A0000000359000000000000000000000000000065BC294442938D4309B712440000803F0000803F0000803F52F977DF59F58F4600000000";

    private const string Foo2Item3Hex =
        "FCACBC0C0A00000003590000000000000000000000000000F041254442DA8E43322212440000803F0000803F0000803F52F977DF59F58F4600000000";

    private const string Foo2Item4Hex =
        "FDACBC0C0A00000003590000000000000000000000000000896D1444E6269243EA7415440000803F0000803F0000803F52F977DF59F58F4600000000";

    private const string Foo2FallTriggerHex =
        "A921F0B00101000001000000000000000000000000000000474647420D3533426801A642000000000000000000000000D901BB15E20C43424574304251E3A04231104C425A1D4142BD46D942CBCDCDCDCCCDCDCDCACDCDCDCBCDCDCDCCCDCDCDCACDCDCD06000100849CC085000000000000803F0000004000004040";

    private const string Foo2FloorTriggerHex =
        "D0A717320101000001000000000000000000000000000000E6BD42429C6C424209B0AB420000000000000000000000005EB2E51708403342B8AFE3417D1F814288607B425A08FA41D2D90143CBCDCDCDCBCDCDCDCACDCDCDCBCDCDCDCBCDCDCDCACDCDCD050001007BDB755E000000000000803F0000004000004040";

    private const string Foo2ResetTriggerHex =
        "4DDF271701010000010000000000000000000000000000008D905042528DE541A2F9CA42000000000000000000000000853EE4E9CC312342C389D14153A4334245D1A2428D1A64426ACE0243CBCDCDCDCCCDCDCDCACDCDCDCBCDCDCDCCCDCDCDCACDCDCD06001100B2C244BC000000000000803F0000004000004040";

    private const string Foo2SdaCamHex =
        "F8DE1500070000005AE10E43574E02435EB1914344B10E43E12C0243C3349143F9DBCABCCCCD7D3FF06A03BE115D7BBF5A647E305101423E0000964200000000000000000000000000000000000000000000B442000040C0000040400000803F8F01000000000000";

    private const string Foo2FallCamHex =
        "849CC0850700000011E83F4262753442FA01DF4200000000000000000000803F000000000000803F000000000000803F00000000000000000000964200000000000000000000000000000000000000000000000000000000000080400000803F8F01000000000000";

    private const string Foo2FloorCamHex =
        "7BDB755E070000002C6356420D850B4233F2B54200000000000000000000803F000000000000803F000000000000803F000000000000000000009642000000000000000000000000000000000000000000000000000040C0000000400000803F8F01000000000000";

    private const string Foo2EnvHex =
        "AD3912000000000027054CC3F8DE1500";

    private const string Foo2HsAtblHex =
        "4154424C060000000600000007000000010000003D419C0FA4EFCF68FC4CB0E45D68190F25C91F2D1ABCEAFFF000000000000000000080BF010001005C010000FFFFFFFFFFFFFFFFFFFFFFFFF000000000000000000080BF0100010060010000FFFFFFFFFFFFFFFFFFFFFFFFF000000000000000000080BF0100010064010000FFFFFFFFFFFFFFFFFFFFFFFFF000000000000000000080BF0100010068010000FFFFFFFFFFFFFFFFFFFFFFFFF000000000000000000080BF010001006C010000FFFFFFFFFFFFFFFFFFFFFFFFF000000000000000000080BF0100010070010000FFFFFFFFFFFFFFFFFFFFFFFFB18C0934000000000000000000000000AF68DC07010000000000000000000000561CB909020000000000000000000000B9062293030000000000000000000000C016DA09040000000000000000000000258CB90B050000000000000000000000AFA41500050000000000000000000000000000000100000002000000030000000400000005000000";

    private const string Foo2SdAtblHex =
        "4154424C0A0000000C000000350000000000000090A298551A8E978DA1BE30909149EBF8054CB68674B4FDBB0AD4828880C0B3477A5515BED7730277F000000000000000000080BF010001000C050000FFFFFFFFFFFFFFFFFFFFFFFFF000000000000000000080BF0100010010050000FFFFFFFFFFFFFFFFFFFFFFFFF000000000000000000080BF0100010014050000FFFFFFFFFFFFFFFFFFFFFFFFF000000000000000000080BF0100010018050000FFFFFFFFFFFFFFFFFFFFFFFFF000000000000000000080BF010001001C050000FFFFFFFFFFFFFFFFFFFFFFFFF0000000ABAAAA3E000000000100010020050000FFFFFFFFFFFFFFFFFFFFFFFFF0000000AAAA2A3EABAAAA3E0100010024050000FFFFFFFFFFFFFFFFFFFFFFFFF00000000000003F0000003F0100010028050000FFFFFFFFFFFFFFFFFFFFFFFFF000000000000000000080BF010001002C050000FFFFFFFFFFFFFFFFFFFFFFFFF000000000000000000080BF0100010030050000FFFFFFFFFFFFFFFFFFFFFFFFF000000000000000000080BF0100010034050000FFFFFFFFFFFFFFFFFFFFFFFFF000000000000000000080BF0100010038050000FFFFFFFFFFFFFFFFFFFFFFFF134E3D72000000000000000000000000BA36925D0100000000000000000000008596D21E0100000000000000000000006A19BC620200000000000000000000001102114E02000000000000000000000022408BA502000000000000000000000058A78AC9030000000000000000000000FF8FDFB40300000000000000000000001C9B6BA2030000000000000000000000E57CB3480100000000000000000000007EA38CD3010000000000000000000000ED408349010000000000000000000000B4C2669101000000000000000000000082266CCF04000000000000000000000043B7338E02000000000000000000000052CF0BC8020000000000000000000000B016747403000000000000000000000060A786720300000000000000000000005D03E6FF01000000000000000000000042E9828A010000000000000000000000A8595AA40100000000000000000000007883775B0100000000000000000000001E8FE1CD010000000000000000000000BE61AFCE010000000000000000000000CC0EB3CE010000000000000000000000100A1810050000000000000000000000565E9BB20500000000000000000000009A24513D05000000000000000000000060253E8D05000000000000000000000087012564050000000000000000000000B45612F3050000000000000000000000E3D158F106000000000000000000000067DE11B20600000000000000000000001E898EED060000000000000000000000996A1813060000000000000000000000C3DE48D1070000000000000000000000CBBF1B8A0700000000000000000000001201B7090100000000000000000000009C0D1D5E01000000000000000000000029466AEB010000000000000000000000C91838EC01000000000000000000000021A93EF4080000000000000000000000AAF846310800000000000000000000005A3DE9DE090000000000000000000000793D2311010000000000000000000000477BD3B901000000000000000000000001DC753B0A000000000000000000000002DC753B0A000000000000000000000003DC753B0A000000000000000000000004DC753B0A000000000000000000000080FDDF370B0000000000000000000000D9148B4C0B0000000000000000000000C74D23DA0B0000000000000000000000000000000100000002000000030000000400000005000000050000000500000006000000070000000800000009000000";

    private const string Foo4StartHex =
        "B2C244BC0300000001000000000000000000000000000000C20C1C445AAFA343C8481F440000803F0000803F0000803FD5F1E796";

    private const string Foo4E1Hex =
        "802300000200000001000000000000000000000000000000F6DA2444BA449D43192E21440000803F0000803F0000803F3FABFB8F0000803F0000B4420000803F0000803F010001000100010001CD00000000000000003442CDCDCDCDCDCDCDCD0000803F0000803F0000803F0000803F0000803F0000803FCDCDCDCD";

    private const string Foo4E2Hex =
        "812300000200000001000000000000000000000000000000D2E22B4421439D43812521440000803F0000803F0000803F3FABFB8F0000803F0000B4420000803F0000803F010001000100010001CD00000000000000003442CDCDCDCDCDCDCDCD0000803F0000803F0000803F0000803F0000803F0000803FCDCDCDCD";

    private const string Foo4Item5Hex =
        "FEACBC0C0A0000000359000000000000000000000000000092061C44A1F8A3430C011C440000803F0000803F0000803F52F977DF59F58F4600000000";

    private const string Foo4Item6Hex =
        "FFACBC0C0A00000003590000000000000000000000000000B2271B44B686A243324F1A440000803F0000803F0000803F52F977DF59F58F4600000000";

    private const string Foo4Item7Hex =
        "00ADBC0C0A0000000359000000000000000000000000000092E322449D2D9F43CF811E440000803F0000803F0000803F52F977DF59F58F4600000000";

    private const string Foo4SdbTriggerHex =
        "F3E062050102000001000000000000000000000000000000CB06214483889D430CD61E44000000000000000000000000179E79D309231F4409909B434A8812447E3136445D5BA4436A392844B9CDCDCDC3CDCDCDB9CDCDCDB9CDCDCDC3CDCDCDB9CDCDCD05000100F9DE1500000000000000803F000000400000404006000100F8DE1500000000000000803F0000004000004040";

    private const string Foo4SdaCamHex =
        "F8DE150007000000B48C3C445718A443754F1344FC563C44F6D8A343D05D1344C1EBF4BE466A5E3FFFE6023E692F843EDEF99BB13A52773F000096420000000000000000000000000000000000000000000087436666A6BF000060400000803F8F01000000000000";

    private const string Foo4SdbCamHex =
        "F9DE1500070000008D3629448F15A04361DC1D4400000000000000000000803F000000000000803F000000000000803F000000000000000000009642000000000000000000000000000000000000000000008743000080C0000040400000803F8F01000000000000";

    private const string Foo4EnvHex =
        "AD3912000000000007792E9FF8DE1500";

    private static byte[] GetFoo4HsAtblBytes()
    {
        byte[] prefix = Convert.FromHexString(Foo2HsAtblHex);
        byte[] full = new byte[prefix.Length + 372];
        Buffer.BlockCopy(prefix, 0, full, 0, prefix.Length);
        return full;
    }

    private static AssetRecord MakeRecord(string name, uint id, AssetType type, uint flags, byte[] data) =>
        new()
        {
            AssetID = id,
            AssetName = name,
            AssetFileName = "",
            AssetKind = new AssetKind(type),
            Flags = (AssetFlags)flags,
            Data = data,
            FileSize = data.Length,
            Game = GameVersion.N100F,
            Platform = Platform.PlayStation2
        };

    private static void AssertVector3Close(float expectedX, float expectedY, float expectedZ, Vector3 actual, float tolerance = 1e-3f)
    {
        Assert.InRange(MathF.Abs(expectedX - actual.X), 0f, tolerance);
        Assert.InRange(MathF.Abs(expectedY - actual.Y), 0f, tolerance);
        Assert.InRange(MathF.Abs(expectedZ - actual.Z), 0f, tolerance);
    }

    public static IEnumerable<object[]> All26AppendixAFixtures()
    {
        yield return ["FOO2/START", 0xBC44C2B2u, AssetType.Player, 0x2u, Convert.FromHexString(Foo2StartHex)];
        yield return ["FOO2/VIL1", 0x0B9956B8u, AssetType.NPC, 0x2u, Convert.FromHexString(Foo2Vil1Hex)];
        yield return ["FOO2/ITEM1", 0x0CBCACFAu, AssetType.Pickup, 0x2u, Convert.FromHexString(Foo2Item1Hex)];
        yield return ["FOO2/ITEM2", 0x0CBCACFBu, AssetType.Pickup, 0x2u, Convert.FromHexString(Foo2Item2Hex)];
        yield return ["FOO2/ITEM3", 0x0CBCACFCu, AssetType.Pickup, 0x2u, Convert.FromHexString(Foo2Item3Hex)];
        yield return ["FOO2/ITEM4", 0x0CBCACFDu, AssetType.Pickup, 0x2u, Convert.FromHexString(Foo2Item4Hex)];
        yield return ["FOO2/FALLTRIGGER", 0xB0F021A9u, AssetType.Trigger, 0x2u, Convert.FromHexString(Foo2FallTriggerHex)];
        yield return ["FOO2/FLOORTRIGGER", 0x3217A7D0u, AssetType.Trigger, 0x2u, Convert.FromHexString(Foo2FloorTriggerHex)];
        yield return ["FOO2/RESETTRIGGER", 0x1727DF4Du, AssetType.Trigger, 0x2u, Convert.FromHexString(Foo2ResetTriggerHex)];
        yield return ["FOO2/SDA", 0x0015DEF8u, AssetType.Camera, 0x2u, Convert.FromHexString(Foo2SdaCamHex)];
        yield return ["FOO2/FALLCAM", 0x85C09C84u, AssetType.Camera, 0x2u, Convert.FromHexString(Foo2FallCamHex)];
        yield return ["FOO2/FLOORCAM", 0x5E75DB7Bu, AssetType.Camera, 0x2u, Convert.FromHexString(Foo2FloorCamHex)];
        yield return ["FOO2/ENV", 0x001239ADu, AssetType.Environment, 0x2u, Convert.FromHexString(Foo2EnvHex)];
        yield return ["FOO2/hs.ATBL", 0x8E62E340u, AssetType.AnimationTable, 0x6u, Convert.FromHexString(Foo2HsAtblHex)];
        yield return ["FOO2/sd.ATBL", 0x954F29D6u, AssetType.AnimationTable, 0x6u, Convert.FromHexString(Foo2SdAtblHex)];
        yield return ["FOO4/START", 0xBC44C2B2u, AssetType.Player, 0x2u, Convert.FromHexString(Foo4StartHex)];
        yield return ["FOO4/E1", 0x00002380u, AssetType.NPC, 0x2u, Convert.FromHexString(Foo4E1Hex)];
        yield return ["FOO4/E2", 0x00002381u, AssetType.NPC, 0x2u, Convert.FromHexString(Foo4E2Hex)];
        yield return ["FOO4/ITEM5", 0x0CBCACFEu, AssetType.Pickup, 0x2u, Convert.FromHexString(Foo4Item5Hex)];
        yield return ["FOO4/ITEM6", 0x0CBCACFFu, AssetType.Pickup, 0x2u, Convert.FromHexString(Foo4Item6Hex)];
        yield return ["FOO4/ITEM7", 0x0CBCAD00u, AssetType.Pickup, 0x2u, Convert.FromHexString(Foo4Item7Hex)];
        yield return ["FOO4/SDBTRIGGER", 0x0562E0F3u, AssetType.Trigger, 0x2u, Convert.FromHexString(Foo4SdbTriggerHex)];
        yield return ["FOO4/SDA", 0x0015DEF8u, AssetType.Camera, 0x2u, Convert.FromHexString(Foo4SdaCamHex)];
        yield return ["FOO4/SDB", 0x0015DEF9u, AssetType.Camera, 0x2u, Convert.FromHexString(Foo4SdbCamHex)];
        yield return ["FOO4/ENV", 0x001239ADu, AssetType.Environment, 0x2u, Convert.FromHexString(Foo4EnvHex)];
        yield return ["FOO4/hs.ATBL", 0x8E62E340u, AssetType.AnimationTable, 0x6u, GetFoo4HsAtblBytes()];
    }

    [Theory]
    [MemberData(nameof(All26AppendixAFixtures))]
    public void All26AppendixAFixturesRoundTripByteIdenticallyUnderPrototypeProfile(
        string fixtureName,
        uint assetId,
        AssetType assetType,
        uint flags,
        byte[] originalBytes)
    {
        var profile = CreatePrototype2001Profile(Platform.PlayStation2);
        var record = MakeRecord(fixtureName, assetId, assetType, flags, originalBytes);

        Assert.True(EvilHopStoragePolicy.IsNonDefaultProfile(profile, GameVersion.N100F, Platform.PlayStation2));
        Assert.True(EvilHopStoragePolicy.ShouldStoreAsEvilHop(record, GameVersion.N100F, Platform.PlayStation2, profile));

        if (!EvilHopStoragePolicy.IsOptInAssetType(assetType))
            Assert.False(EvilHopStoragePolicy.ShouldStoreAsEvilHop(record, GameVersion.N100F, Platform.PlayStation2));

        var host = AssetHost.FromRecord(record, preferEvilHop: true, formatProfile: profile);

        Assert.True(host.IsEvilHopBacked, $"Fixture {fixtureName} should be EvilHop-backed.");
        Assert.False(host.IsTransitionalLegacyBacked, $"Fixture {fixtureName} should not fall back to legacy.");
        Assert.Null(host.LoadDiagnostic);
        Assert.Equal(profile, host.FormatProfile);

        var roundTripped = host.ToAssetRecord();
        Assert.Equal(originalBytes, roundTripped.Data);

        var roundTrippedExplicit = host.ToAssetRecord(GameVersion.N100F, Platform.PlayStation2);
        Assert.Equal(originalBytes, roundTrippedExplicit.Data);
    }

    [Fact]
    public void AppendixAFoo2AndFoo4DecodedFieldsMatchExpectedValues()
    {
        var profile = CreatePrototype2001Profile(Platform.PlayStation2);

        // FOO2 START (PLYR)
        var foo2Start = AssetHost.FromRecord(MakeRecord("START", 0xBC44C2B2, AssetType.Player, 0x2, Convert.FromHexString(Foo2StartHex)), formatProfile: profile);
        Assert.True(foo2Start.TryGetEvilHopAsset<PlayerAsset>(out var startPlayer));
        Assert.Equal(0xBC44C2B2u, startPlayer.Physical.BaseId.Value);
        Assert.Equal((byte)3, startPlayer.Physical.BaseType);
        Assert.Equal((byte)0, startPlayer.Physical.LinkCount);
        Assert.Equal(0x96E7F1D5u, startPlayer.Physical.ModelId.Value);
        Assert.Equal(EntityFlags.Visible, startPlayer.EntityFlags);
        AssertVector3Close(49.49689f, 44.632698f, 83.589066f, startPlayer.Position);
        Assert.Empty(startPlayer.Links);

        // FOO2 VIL1 (NPC )
        var foo2Vil1 = AssetHost.FromRecord(MakeRecord("VIL1", 0x0B9956B8, AssetType.NPC, 0x2, Convert.FromHexString(Foo2Vil1Hex)), formatProfile: profile);
        Assert.True(foo2Vil1.TryGetEvilHopAsset<NPCAsset>(out var vil1));
        Assert.Equal(0x0B9956B8u, vil1.Physical.BaseId.Value);
        Assert.Equal((byte)2, vil1.Physical.BaseType);
        Assert.Equal((byte)0, vil1.Physical.LinkCount);
        Assert.Equal(0x8FFBAB3Fu, vil1.Physical.ModelId.Value);
        Assert.Equal(EntityFlags.Visible, vil1.EntityFlags);
        AssertVector3Close(668.055f, 280.389f, 582.206f, vil1.Position);
        Assert.Empty(vil1.Links);

        // FOO2 ITEM1..ITEM4 (PKUP)
        var item1 = AssetHost.FromRecord(MakeRecord("ITEM1", 0x0CBCACFA, AssetType.Pickup, 0x2, Convert.FromHexString(Foo2Item1Hex)), formatProfile: profile);
        Assert.True(item1.TryGetEvilHopAsset<PickupAsset>(out var pkup1));
        Assert.Equal(0x0CBCACFAu, pkup1.Physical.BaseId.Value);
        Assert.Equal((byte)10, pkup1.Physical.BaseType);
        Assert.Equal(0xDF77F952u, pkup1.Physical.ModelId.Value);
        Assert.Equal(0x468FF559u, pkup1.PickupHash);
        Assert.Equal((short)0, pkup1.PickupValue);
        Assert.Equal(EntityFlags.Visible | EntityFlags.Stackable, pkup1.EntityFlags);
        AssertVector3Close(696.3882f, 278.73758f, 590.4253f, pkup1.Position);

        var item2 = AssetHost.FromRecord(MakeRecord("ITEM2", 0x0CBCACFB, AssetType.Pickup, 0x2, Convert.FromHexString(Foo2Item2Hex)), formatProfile: profile);
        Assert.True(item2.TryGetEvilHopAsset<PickupAsset>(out var pkup2));
        Assert.Equal(0x0CBCACFBu, pkup2.Physical.BaseId.Value);
        AssertVector3Close(678.94366f, 283.15045f, 586.8599f, pkup2.Position);

        var item3 = AssetHost.FromRecord(MakeRecord("ITEM3", 0x0CBCACFC, AssetType.Pickup, 0x2, Convert.FromHexString(Foo2Item3Hex)), formatProfile: profile);
        Assert.True(item3.TryGetEvilHopAsset<PickupAsset>(out var pkup3));
        Assert.Equal(0x0CBCACFCu, pkup3.Physical.BaseId.Value);
        AssertVector3Close(661.0303f, 285.70514f, 584.5343f, pkup3.Position);

        var item4 = AssetHost.FromRecord(MakeRecord("ITEM4", 0x0CBCACFD, AssetType.Pickup, 0x2, Convert.FromHexString(Foo2Item4Hex)), formatProfile: profile);
        Assert.True(item4.TryGetEvilHopAsset<PickupAsset>(out var pkup4));
        Assert.Equal(0x0CBCACFDu, pkup4.Physical.BaseId.Value);
        AssertVector3Close(593.7115f, 292.3039f, 597.8268f, pkup4.Position);

        // FOO2 FALLTRIGGER, FLOORTRIGGER, RESETTRIGGER (TRIG)
        var fallTrigHost = AssetHost.FromRecord(MakeRecord("FALLTRIGGER", 0xB0F021A9, AssetType.Trigger, 0x2, Convert.FromHexString(Foo2FallTriggerHex)), formatProfile: profile);
        Assert.True(fallTrigHost.TryGetEvilHopAsset<TriggerAsset>(out var fallTrig));
        Assert.Equal(0xB0F021A9u, fallTrig.Physical.BaseId.Value);
        Assert.Equal((byte)1, fallTrig.Physical.LinkCount);
        Assert.Equal(0x15BB01D9u, fallTrig.Physical.ModelId.Value);
        AssertVector3Close(49.81863f, 44.801807f, 83.00275f, fallTrig.Position);
        AssertVector3Close(48.76258f, 44.113544f, 80.44398f, fallTrig.TriggerPosition0);
        AssertVector3Close(51.015812f, 48.278664f, 108.63816f, fallTrig.TriggerPosition1);
        Assert.Single(fallTrig.Links);
        Assert.Equal((short)6, fallTrig.Links[0].SourceEvent);
        Assert.Equal((short)1, fallTrig.Links[0].DestinationEvent);
        Assert.Equal(0x85C09C84u, fallTrig.Links[0].DestinationAssetId.Value);
        Assert.Equal(new[] { 0f, 1f, 2f, 3f }, fallTrig.Links[0].Params.Select(p => p switch
        {
            FloatParameter fp => fp.Value,
            IntParameter ip => BitConverter.Int32BitsToSingle(ip.Value),
            AssetIdParameter ap => BitConverter.UInt32BitsToSingle(ap.Value.Value),
            RawParameter rp => BitConverter.ToSingle(rp.Bytes.AsSpan()),
            _ => throw new InvalidOperationException($"Unexpected parameter type: {p.GetType().Name}")
        }).ToArray());

        var floorTrigHost = AssetHost.FromRecord(MakeRecord("FLOORTRIGGER", 0x3217A7D0, AssetType.Trigger, 0x2, Convert.FromHexString(Foo2FloorTriggerHex)), formatProfile: profile);
        Assert.True(floorTrigHost.TryGetEvilHopAsset<TriggerAsset>(out var floorTrig));
        Assert.Equal(0x3217A7D0u, floorTrig.Physical.BaseId.Value);
        Assert.Equal(0x17E5B25Eu, floorTrig.Physical.ModelId.Value);
        AssertVector3Close(48.685448f, 48.606064f, 85.84382f, floorTrig.Position);
        Assert.Single(floorTrig.Links);
        Assert.Equal((short)5, floorTrig.Links[0].SourceEvent);
        Assert.Equal((short)1, floorTrig.Links[0].DestinationEvent);
        Assert.Equal(0x5E75DB7Bu, floorTrig.Links[0].DestinationAssetId.Value);

        var resetTrigHost = AssetHost.FromRecord(MakeRecord("RESETTRIGGER", 0x1727DF4D, AssetType.Trigger, 0x2, Convert.FromHexString(Foo2ResetTriggerHex)), formatProfile: profile);
        Assert.True(resetTrigHost.TryGetEvilHopAsset<TriggerAsset>(out var resetTrig));
        Assert.Equal(0x1727DF4Du, resetTrig.Physical.BaseId.Value);
        Assert.Equal(0xE9E43E85u, resetTrig.Physical.ModelId.Value);
        AssertVector3Close(52.141163f, 28.694004f, 101.487564f, resetTrig.Position);
        Assert.Single(resetTrig.Links);
        Assert.Equal((short)6, resetTrig.Links[0].SourceEvent);
        Assert.Equal((short)17, resetTrig.Links[0].DestinationEvent);
        Assert.Equal(0xBC44C2B2u, resetTrig.Links[0].DestinationAssetId.Value);

        // FOO2 SDA, FALLCAM, FLOORCAM (CAM )
        var sdaHost = AssetHost.FromRecord(MakeRecord("SDA", 0x0015DEF8, AssetType.Camera, 0x2, Convert.FromHexString(Foo2SdaCamHex)), formatProfile: profile);
        Assert.True(sdaHost.TryGetEvilHopAsset<CameraAsset>(out var sdaCam));
        Assert.Equal(0x0015DEF8u, sdaCam.Physical.BaseId.Value);
        Assert.Equal((byte)7, sdaCam.Physical.BaseType);
        AssertVector3Close(142.88028f, 130.30602f, 291.38568f, sdaCam.Position);

        var fallCamHost = AssetHost.FromRecord(MakeRecord("FALLCAM", 0x85C09C84, AssetType.Camera, 0x2, Convert.FromHexString(Foo2FallCamHex)), formatProfile: profile);
        Assert.True(fallCamHost.TryGetEvilHopAsset<CameraAsset>(out var fallCam));
        Assert.Equal(0x85C09C84u, fallCam.Physical.BaseId.Value);
        Assert.Equal((byte)7, fallCam.Physical.BaseType);
        AssertVector3Close(47.976627f, 45.11463f, 111.50386f, fallCam.Position);

        var floorCamHost = AssetHost.FromRecord(MakeRecord("FLOORCAM", 0x5E75DB7B, AssetType.Camera, 0x2, Convert.FromHexString(Foo2FloorCamHex)), formatProfile: profile);
        Assert.True(floorCamHost.TryGetEvilHopAsset<CameraAsset>(out var floorCam));
        Assert.Equal(0x5E75DB7Bu, floorCam.Physical.BaseId.Value);
        Assert.Equal((byte)7, floorCam.Physical.BaseType);
        AssertVector3Close(53.596848f, 34.879932f, 90.973045f, floorCam.Position);

        // FOO2 ENV
        var envHost = AssetHost.FromRecord(MakeRecord("ENV", 0x001239AD, AssetType.Environment, 0x2, Convert.FromHexString(Foo2EnvHex)), formatProfile: profile);
        Assert.True(envHost.TryGetEvilHopAsset<EnvironmentAsset>(out var foo2Env));
        Assert.Equal(0x001239ADu, foo2Env.Physical.BaseId.Value);
        Assert.Equal(0xC34C0527u, foo2Env.BspId.Value);
        Assert.Equal(0x0015DEF8u, foo2Env.StartCameraId.Value);

        // FOO2 hs.ATBL & sd.ATBL
        var foo2HsHost = AssetHost.FromRecord(MakeRecord("hs.ATBL", 0x8E62E340, AssetType.AnimationTable, 0x6, Convert.FromHexString(Foo2HsAtblHex)), formatProfile: profile);
        Assert.True(foo2HsHost.TryGetEvilHopAsset<AnimationTableAsset>(out var foo2Hs));
        Assert.Equal(6, foo2Hs.Raw.Count);
        Assert.Equal(6, foo2Hs.Files.Count);
        Assert.Equal(7, foo2Hs.States.Count);
        Assert.Equal(1u, foo2Hs.ConstructFunc);
        Assert.Equal(0x0F9C413Du, foo2Hs.Raw[0].Value);
        Assert.Equal(0x34098CB1u, foo2Hs.States[0].StateId);
        Assert.Equal(0u, foo2Hs.States[0].FileIndex);

        var foo2SdHost = AssetHost.FromRecord(MakeRecord("sd.ATBL", 0x954F29D6, AssetType.AnimationTable, 0x6, Convert.FromHexString(Foo2SdAtblHex)), formatProfile: profile);
        Assert.True(foo2SdHost.TryGetEvilHopAsset<AnimationTableAsset>(out var foo2Sd));
        Assert.Equal(10, foo2Sd.Raw.Count);
        Assert.Equal(12, foo2Sd.Files.Count);
        Assert.Equal(53, foo2Sd.States.Count);
        Assert.Equal(0u, foo2Sd.ConstructFunc);
        Assert.Equal(0x5598A290u, foo2Sd.Raw[0].Value);
        Assert.Equal(0x723D4E13u, foo2Sd.States[0].StateId);
        Assert.Equal(0u, foo2Sd.States[0].FileIndex);

        // FOO4 START, E1, E2, ITEM5..7, SDBTRIGGER, SDA, SDB, ENV
        var foo4Start = AssetHost.FromRecord(MakeRecord("START", 0xBC44C2B2, AssetType.Player, 0x2, Convert.FromHexString(Foo4StartHex)), formatProfile: profile);
        Assert.True(foo4Start.TryGetEvilHopAsset<PlayerAsset>(out var p4));
        Assert.Equal(0xBC44C2B2u, p4.Physical.BaseId.Value);
        Assert.Equal(0x96E7F1D5u, p4.Physical.ModelId.Value);
        AssertVector3Close(624.19934f, 327.36993f, 637.1372f, p4.Position);

        var foo4E1 = AssetHost.FromRecord(MakeRecord("E1", 0x00002380, AssetType.NPC, 0x2, Convert.FromHexString(Foo4E1Hex)), formatProfile: profile);
        Assert.True(foo4E1.TryGetEvilHopAsset<NPCAsset>(out var e1));
        Assert.Equal(0x00002380u, e1.Physical.BaseId.Value);
        Assert.Equal(0x8FFBAB3Fu, e1.Physical.ModelId.Value);
        AssertVector3Close(659.42126f, 314.53693f, 644.7203f, e1.Position);

        var foo4E2 = AssetHost.FromRecord(MakeRecord("E2", 0x00002381, AssetType.NPC, 0x2, Convert.FromHexString(Foo4E2Hex)), formatProfile: profile);
        Assert.True(foo4E2.TryGetEvilHopAsset<NPCAsset>(out var e2));
        Assert.Equal(0x00002381u, e2.Physical.BaseId.Value);
        Assert.Equal(0x8FFBAB3Fu, e2.Physical.ModelId.Value);
        AssertVector3Close(687.54407f, 314.52444f, 644.586f, e2.Position);

        var item5 = AssetHost.FromRecord(MakeRecord("ITEM5", 0x0CBCACFE, AssetType.Pickup, 0x2, Convert.FromHexString(Foo4Item5Hex)), formatProfile: profile);
        Assert.True(item5.TryGetEvilHopAsset<PickupAsset>(out var pkup5));
        Assert.Equal(0x0CBCACFEu, pkup5.Physical.BaseId.Value);
        Assert.Equal(0xDF77F952u, pkup5.Physical.ModelId.Value);
        Assert.Equal(0x468FF559u, pkup5.PickupHash);
        AssertVector3Close(624.10266f, 327.9424f, 624.01636f, pkup5.Position);

        var item6 = AssetHost.FromRecord(MakeRecord("ITEM6", 0x0CBCACFF, AssetType.Pickup, 0x2, Convert.FromHexString(Foo4Item6Hex)), formatProfile: profile);
        Assert.True(item6.TryGetEvilHopAsset<PickupAsset>(out var pkup6));
        Assert.Equal(0x0CBCACFFu, pkup6.Physical.BaseId.Value);
        AssertVector3Close(620.62024f, 325.05243f, 617.2374f, pkup6.Position);

        var item7 = AssetHost.FromRecord(MakeRecord("ITEM7", 0x0CBCAD00, AssetType.Pickup, 0x2, Convert.FromHexString(Foo4Item7Hex)), formatProfile: profile);
        Assert.True(item7.TryGetEvilHopAsset<PickupAsset>(out var pkup7));
        Assert.Equal(0x0CBCAD00u, pkup7.Physical.BaseId.Value);
        AssertVector3Close(651.5558f, 318.35635f, 634.02826f, pkup7.Position);

        var sdbTrigHost = AssetHost.FromRecord(MakeRecord("SDBTRIGGER", 0x0562E0F3, AssetType.Trigger, 0x2, Convert.FromHexString(Foo4SdbTriggerHex)), formatProfile: profile);
        Assert.True(sdbTrigHost.TryGetEvilHopAsset<TriggerAsset>(out var sdbTrig));
        Assert.Equal(0x0562E0F3u, sdbTrig.Physical.BaseId.Value);
        Assert.Equal((byte)2, sdbTrig.Physical.LinkCount);
        Assert.Equal(0xD3799E17u, sdbTrig.Physical.ModelId.Value);
        AssertVector3Close(644.10614f, 315.0665f, 635.3445f, sdbTrig.Position);
        Assert.Equal(2, sdbTrig.Links.Count);
        Assert.Equal((short)5, sdbTrig.Links[0].SourceEvent);
        Assert.Equal((short)1, sdbTrig.Links[0].DestinationEvent);
        Assert.Equal(0x0015DEF9u, sdbTrig.Links[0].DestinationAssetId.Value);
        Assert.Equal((short)6, sdbTrig.Links[1].SourceEvent);
        Assert.Equal((short)1, sdbTrig.Links[1].DestinationEvent);
        Assert.Equal(0x0015DEF8u, sdbTrig.Links[1].DestinationAssetId.Value);

        var foo4SdaHost = AssetHost.FromRecord(MakeRecord("SDA", 0x0015DEF8, AssetType.Camera, 0x2, Convert.FromHexString(Foo4SdaCamHex)), formatProfile: profile);
        Assert.True(foo4SdaHost.TryGetEvilHopAsset<CameraAsset>(out var foo4Sda));
        Assert.Equal(0x0015DEF8u, foo4Sda.Physical.BaseId.Value);
        AssertVector3Close(754.1985f, 328.19016f, 589.2415f, foo4Sda.Position);

        var foo4SdbHost = AssetHost.FromRecord(MakeRecord("SDB", 0x0015DEF9, AssetType.Camera, 0x2, Convert.FromHexString(Foo4SdbCamHex)), formatProfile: profile);
        Assert.True(foo4SdbHost.TryGetEvilHopAsset<CameraAsset>(out var foo4Sdb));
        Assert.Equal(0x0015DEF9u, foo4Sdb.Physical.BaseId.Value);
        AssertVector3Close(676.85236f, 320.16843f, 631.4434f, foo4Sdb.Position);

        var foo4EnvHost = AssetHost.FromRecord(MakeRecord("ENV", 0x001239AD, AssetType.Environment, 0x2, Convert.FromHexString(Foo4EnvHex)), formatProfile: profile);
        Assert.True(foo4EnvHost.TryGetEvilHopAsset<EnvironmentAsset>(out var foo4Env));
        Assert.Equal(0x001239ADu, foo4Env.Physical.BaseId.Value);
        Assert.Equal(0x9F2E7907u, foo4Env.BspId.Value);
        Assert.Equal(0x0015DEF8u, foo4Env.StartCameraId.Value);
    }

    [Fact]
    public void Problem1b_Foo4HsAtbl744BytesDecodesAll7StatesAndPreserves372ZeroTail()
    {
        var profile = CreatePrototype2001Profile(Platform.PlayStation2);
        byte[] original = GetFoo4HsAtblBytes();
        Assert.Equal(744, original.Length);

        var record = MakeRecord("hs.ATBL", 0x8E62E340, AssetType.AnimationTable, 0x6, original);
        var host = AssetHost.FromRecord(record, preferEvilHop: true, formatProfile: profile);

        Assert.True(host.IsEvilHopBacked);
        Assert.Null(host.LoadDiagnostic);
        Assert.True(host.TryGetEvilHopAsset<AnimationTableAsset>(out var atbl));

        Assert.Equal(6, atbl.Raw.Count);
        Assert.Equal(6, atbl.Files.Count);
        Assert.Equal(7, atbl.States.Count);
        Assert.Equal(1u, atbl.ConstructFunc);

        var expectedStates = new (uint StateId, uint FileIndex)[]
        {
            (0x34098CB1u, 0u),
            (0x07DC68AFu, 1u),
            (0x09B91C56u, 2u),
            (0x932206B9u, 3u),
            (0x09DA16C0u, 4u),
            (0x0BB98C25u, 5u),
            (0x0015A4AFu, 5u),
        };

        for (int i = 0; i < expectedStates.Length; i++)
        {
            var state = atbl.States[i];
            Assert.Equal(expectedStates[i].StateId, state.StateId);
            Assert.Equal(expectedStates[i].FileIndex, state.FileIndex);
            Assert.Equal(0u, state.EffectCount);
            Assert.Equal(0u, state.EffectOffset);
            Assert.Equal(0f, state.Speed);
            Assert.Equal(0u, state.SubStateId);
            Assert.Equal(0u, state.SubStateCount);
        }

        byte[] roundTripped = host.ToAssetRecord().Data;
        Assert.Equal(744, roundTripped.Length);
        Assert.Equal(original, roundTripped);
    }

    private static byte[] BuildRawPrototype2001Archive(
        DateTimeOffset createdDate,
        string createdDateString,
        (uint Id, string TypeCode, uint Flags, string Name, byte[] Data)[] assets)
    {
        static byte[] WriteBlock(string tag, Action<EndianBinaryWriter> writePayload)
        {
            using var payloadWriter = new EndianBinaryWriter(Endianness.Big);
            writePayload(payloadWriter);
            byte[] payload = payloadWriter.ToArray();

            using var blockWriter = new EndianBinaryWriter(Endianness.Big);
            blockWriter.Write(System.Text.Encoding.ASCII.GetBytes(tag));
            blockWriter.Write(payload.Length);
            blockWriter.Write(payload);
            return blockWriter.ToArray();
        }

        static byte[] Pad2NullTerminated(string value)
        {
            byte[] raw = System.Text.Encoding.ASCII.GetBytes(value);
            int total = raw.Length + 1;
            if ((total & 1) != 0)
                total++;
            byte[] padded = new byte[total];
            Buffer.BlockCopy(raw, 0, padded, 0, raw.Length);
            return padded;
        }

        // Match ArchiveAssetOrdering for Default layer (PLYR before TRIG) and PS2 16-byte inter-asset alignment.
        var layerOrder = assets.ToArray();
        var plusById = new Dictionary<uint, int>();
        var offsetInDpakById = new Dictionary<uint, int>();
        int cursor = 0;
        for (int i = 0; i < layerOrder.Length; i++)
        {
            var a = layerOrder[i];
            offsetInDpakById[a.Id] = cursor;
            int plus = 0;
            if (i < layerOrder.Length - 1)
                plus = (16 - (a.Data.Length % 16)) % 16;
            plusById[a.Id] = plus;
            cursor += a.Data.Length + plus;
        }

        var sortedAssets = assets.OrderBy(a => a.Id).ToArray();
        uint maxAssetSize = sortedAssets.Length > 0 ? (uint)sortedAssets.Max(a => a.Data.Length) : 0u;
        uint maxLayerSize = (uint)cursor;
        uint createdUnix = unchecked((uint)createdDate.ToUnixTimeSeconds());

        byte[] hipa = WriteBlock("HIPA", _ => { });
        byte[] pack = WriteBlock("PACK", w =>
        {
            w.Write(WriteBlock("PVER", p => { p.Write(2); p.Write(1); p.Write(1); })); // ClientVersion.N100FPrototype = 1
            w.Write(WriteBlock("PFLG", p => p.Write(0x2E)));
            w.Write(WriteBlock("PCNT", p =>
            {
                p.Write(sortedAssets.Length);
                p.Write(1); // 1 layer
                p.Write(maxAssetSize);
                p.Write(maxLayerSize);
                p.Write(0u);
            }));
            w.Write(WriteBlock("PCRT", p =>
            {
                p.Write(createdUnix);
                p.Write(Pad2NullTerminated(createdDateString));
            }));
            w.Write(WriteBlock("PMOD", p => p.Write(createdUnix)));
        });

        byte[] BuildDict(int dpakPayloadStart) => WriteBlock("DICT", w =>
        {
            w.Write(WriteBlock("ATOC", atoc =>
            {
                atoc.Write(WriteBlock("AINF", ainf => ainf.Write(0)));
                foreach (var a in sortedAssets)
                {
                    int assetOffset = dpakPayloadStart + offsetInDpakById[a.Id];
                    int plus = plusById[a.Id];
                    atoc.Write(WriteBlock("AHDR", ahdr =>
                    {
                        ahdr.Write(a.Id);
                        ahdr.Write(System.Text.Encoding.ASCII.GetBytes(a.TypeCode));
                        ahdr.Write(assetOffset);
                        ahdr.Write(a.Data.Length);
                        ahdr.Write(plus);
                        ahdr.Write(a.Flags);
                        ahdr.Write(WriteBlock("ADBG", adbg =>
                        {
                            adbg.Write(0); // alignment
                            adbg.Write(Pad2NullTerminated(a.Name));
                            adbg.Write(Pad2NullTerminated(""));
                            adbg.Write(0); // checksum
                        }));
                    }));
                }
            }));
            w.Write(WriteBlock("LTOC", ltoc =>
            {
                ltoc.Write(WriteBlock("LINF", linf => linf.Write(0)));
                ltoc.Write(WriteBlock("LHDR", lhdr =>
                {
                    lhdr.Write(0); // Default layer
                    lhdr.Write(layerOrder.Length);
                    foreach (var a in layerOrder)
                        lhdr.Write(a.Id);
                    lhdr.Write(WriteBlock("LDBG", ldbg => ldbg.Write(-1)));
                }));
            }));
        });

        int preStrmLength = hipa.Length + pack.Length + BuildDict(0).Length;
        // STRM(8) + DHDR(12) + DPAK(8) = 28 bytes directly to payload (no leading padding-amount u32)
        int dpakPayloadStart = preStrmLength + 28;
        byte[] dict = BuildDict(dpakPayloadStart);
        byte[] strm = WriteBlock("STRM", w =>
        {
            w.Write(WriteBlock("DHDR", dhdr => dhdr.Write(-1)));
            w.Write(WriteBlock("DPAK", dpak =>
            {
                int written = 0;
                foreach (var a in layerOrder)
                {
                    dpak.Write(a.Data);
                    written += a.Data.Length;
                    int plus = plusById[a.Id];
                    if (plus > 0)
                    {
                        byte[] pad = new byte[plus];
                        Array.Fill(pad, (byte)0x33);
                        dpak.Write(pad);
                        written += plus;
                    }
                }

                int sectorRem = written % 0x800;
                if (sectorRem != 0)
                {
                    byte[] sectorPad = new byte[0x800 - sectorRem];
                    Array.Fill(sectorPad, (byte)0x33);
                    dpak.Write(sectorPad);
                }
            }));
        });

        return [.. hipa, .. pack, .. dict, .. strm];
    }

    [Fact]
    public void Problems1c1e3_PrototypeArchiveSniffOpenAndSaveRoundTripPreservesProfileAndDpakLayout()
    {
        var prototypeProfile = CreatePrototype2001Profile(Platform.PlayStation2);

        byte[] startBytes = Convert.FromHexString(Foo2StartHex);
        byte[] fallTriggerBytes = Convert.FromHexString(Foo2FallTriggerHex);

        // Build a minimal 2001-06-11 prototype archive with no PLAT, no HIPB, and no DPAK padding-amount u32.
        var createdDate = new DateTimeOffset(2001, 6, 11, 12, 0, 0, TimeSpan.Zero);
        byte[] originalArchiveBytes = BuildRawPrototype2001Archive(
            createdDate,
            "Mon Jun 11 12:00:00 2001",
            [
                (0xBC44C2B2u, "PLYR", 0x2u, "START", startBytes),
                (0xB0F021A9u, "TRIG", 0x2u, "FALLTRIGGER", fallTriggerBytes),
            ]);

        string archivePath = Path.Combine(directory, "FOO2_PROTO.HIP");
        File.WriteAllBytes(archivePath, originalArchiveBytes);

        // Problem 3: loading container must leave Platform == null (never guessed) while retaining sniffed FormatProfile.
        var adapter = new EvilHopContainerAdapter();
        var loadedContainer = adapter.Load(archivePath);
        Assert.Equal(GameVersion.N100F, loadedContainer.Game);
        Assert.Null(loadedContainer.Platform);
        Assert.NotNull(loadedContainer.FormatProfile);
        Assert.Null(loadedContainer.FormatProfile.Platform);
        Assert.False(loadedContainer.FormatProfile.StreamDataHasPaddingField);
        Assert.False(loadedContainer.FormatProfile.EntityHasExtendedFields);
        Assert.False(loadedContainer.FormatProfile.LinkHasExtendedFields);
        Assert.False(loadedContainer.FormatProfile.TriggerHasDirectionAndFlags);
        Assert.False(loadedContainer.FormatProfile.CameraHasExtendedFields);
        Assert.False(loadedContainer.FormatProfile.AnimationTableHasStateSpeed);
        Assert.False(loadedContainer.FormatProfile.EnvironmentHasExtendedFields);
        Assert.False(loadedContainer.FormatProfile.NPCHasExtendedFields);

        // Direct adapter save after supplying Platform must be strictly byte-identical and preserve DPAK layout.
        loadedContainer.Platform = Platform.PlayStation2;
        Assert.Equal(prototypeProfile, loadedContainer.FormatProfile);
        byte[] adapterSavedBytes = adapter.SaveToBytes(loadedContainer, includeHipb: false);
        Assert.Equal(originalArchiveBytes, adapterSavedBytes);

        // Open through Archive.Open supplying Platform via ResolveUnknownPlatform (confirming callback is invoked).
        int platformPromptCount = 0;
        var openResult = Archive.Open(archivePath, new ArchiveOpenOptions
        {
            Subscriptions = false,
            ResolveUnknownPlatform = () =>
            {
                platformPromptCount++;
                return Platform.PlayStation2;
            }
        });

        var archive = openResult.Archive;
        try
        {
            Assert.Equal(1, platformPromptCount);
            Assert.Empty(openResult.Errors);
            Assert.Equal(GameVersion.N100F, archive.Game);
            Assert.Equal(Platform.PlayStation2, archive.Platform);
            Assert.Equal(prototypeProfile, archive.FormatProfile);

            var startHost = archive.GetHost(0xBC44C2B2u);
            var triggerHost = archive.GetHost(0xB0F021A9u);
            Assert.True(startHost.IsEvilHopBacked);
            Assert.Null(startHost.LoadDiagnostic);
            Assert.True(startHost.TryGetEvilHopAsset<PlayerAsset>(out var decodedStart));
            Assert.Equal(0x96E7F1D5u, decodedStart.Physical.ModelId.Value);

            Assert.True(triggerHost.IsEvilHopBacked);
            Assert.Null(triggerHost.LoadDiagnostic);
            Assert.True(triggerHost.TryGetEvilHopAsset<TriggerAsset>(out var decodedTrigger));
            Assert.Single(decodedTrigger.Links);
            Assert.Equal(0x85C09C84u, decodedTrigger.Links[0].DestinationAssetId.Value);

            // Save archive (LegacySave = true to omit HIPB, matching original 2001-06-11 layout).
            string savedPath = Path.Combine(directory, "FOO2_PROTO_SAVED.HIP");
            archive.LegacySave = true;
            archive.Save(savedPath);

            byte[] savedBytes = File.ReadAllBytes(savedPath);

            // Re-sniff saved bytes: must still sniff as 2001-06-11 prototype with StreamDataHasPaddingField == false.
            using (var savedStream = new MemoryStream(savedBytes))
            {
                var resniff = Serializer.Sniff(savedStream);
                Assert.NotNull(resniff.Profile);
                Assert.Equal(GameVersion.N100F, resniff.Profile.Game);
                Assert.Null(resniff.Profile.Platform);
                Assert.False(resniff.Profile.StreamDataHasPaddingField);
                Assert.False(resniff.Profile.EntityHasExtendedFields);
                Assert.False(resniff.Profile.LinkHasExtendedFields);
                Assert.False(resniff.Profile.TriggerHasDirectionAndFlags);
                Assert.False(resniff.Profile.CameraHasExtendedFields);
                Assert.False(resniff.Profile.AnimationTableHasStateSpeed);
                Assert.False(resniff.Profile.EnvironmentHasExtendedFields);
                Assert.False(resniff.Profile.NPCHasExtendedFields);
            }

            // Normalize PMOD (4-byte ModifiedDate written as DateTime.Now by ArchiveService.BuildContainer) and verify byte-identical archive output.
            byte[] normalizedOriginal = ZeroPmodTimestamp(originalArchiveBytes);
            byte[] normalizedSaved = ZeroPmodTimestamp(savedBytes);
            Assert.Equal(normalizedOriginal, normalizedSaved);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void AssetHostSetArchiveTargetUpdatesPlatformWithoutClobberingPrototypeSwitches()
    {
        var ps2Profile = CreatePrototype2001Profile(Platform.PlayStation2);
        var record = MakeRecord("START", 0xBC44C2B2, AssetType.Player, 0x2, Convert.FromHexString(Foo2StartHex));
        var host = AssetHost.FromRecord(record, preferEvilHop: true, formatProfile: ps2Profile);

        host.SetArchiveTarget(GameVersion.N100F, Platform.GameCube);

        var expectedGcProfile = ps2Profile with { Platform = Platform.GameCube };
        Assert.Equal(Platform.GameCube, host.Platform);
        Assert.Equal(expectedGcProfile, host.FormatProfile);
        Assert.False(host.FormatProfile.EntityHasExtendedFields);
        Assert.False(host.FormatProfile.StreamDataHasPaddingField);

        var gcRecord = host.ToAssetRecord();
        // Big-endian BaseId 0xBC44C2B2 at offset 0 and prototype size (52 bytes, not release extended size).
        Assert.Equal(52, gcRecord.Data.Length);
        Assert.Equal(new byte[] { 0xBC, 0x44, 0xC2, 0xB2 }, gcRecord.Data.Take(4).ToArray());
    }

    private static byte[] ZeroPmodTimestamp(byte[] archiveBytes)
    {
        byte[] copy = (byte[])archiveBytes.Clone();
        // Locate ASCII "PMOD" tag (4 bytes) + length (4 bytes) + timestamp (4 bytes)
        for (int i = 0; i <= copy.Length - 12; i++)
        {
            if (copy[i] == (byte)'P' && copy[i + 1] == (byte)'M' && copy[i + 2] == (byte)'O' && copy[i + 3] == (byte)'D')
            {
                copy[i + 8] = 0;
                copy[i + 9] = 0;
                copy[i + 10] = 0;
                copy[i + 11] = 0;
                break;
            }
        }
        return copy;
    }

    private Archive CreatePrototypeArchive(
        FormatProfile prototypeProfile,
        params (uint Id, string TypeCode, uint Flags, string Name, byte[] Data)[] assets)
    {
        var createdDate = new DateTimeOffset(2001, 6, 11, 12, 0, 0, TimeSpan.Zero);
        byte[] archiveBytes = BuildRawPrototype2001Archive(
            createdDate,
            "Mon Jun 11 12:00:00 2001",
            assets);

        string archivePath = Path.Combine(directory, $"PROTO_{Guid.NewGuid():N}.HIP");
        File.WriteAllBytes(archivePath, archiveBytes);

        var openResult = Archive.Open(archivePath, new ArchiveOpenOptions
        {
            Subscriptions = false,
            KnownPlatform = prototypeProfile.Platform ?? Platform.PlayStation2
        });

        Assert.Empty(openResult.Errors);
        Assert.Equal(prototypeProfile, openResult.Archive.FormatProfile);
        return openResult.Archive;
    }

    [Fact]
    public void ArchiveSession_OwnsFormatProfile_AndUpdatesOnSetArchiveHeader()
    {
        var ps2Proto = CreatePrototype2001Profile(Platform.PlayStation2);
        var session = new ArchiveSession(Platform.PlayStation2, GameVersion.N100F, new DateTime(2001, 6, 11), "Mon Jun 11 12:00:00 2001", ps2Proto);
        Assert.Equal(ps2Proto, session.FormatProfile);

        // Changing platform within the same game preserves all prototype switches.
        session.SetArchiveHeader(Platform.GameCube, GameVersion.N100F, new DateTime(2001, 6, 11), "Mon Jun 11 12:00:00 2001");
        Assert.Equal(ps2Proto with { Platform = Platform.GameCube }, session.FormatProfile);
        Assert.False(session.FormatProfile.EntityHasExtendedFields);
        Assert.False(session.FormatProfile.StreamDataHasPaddingField);

        // Changing game falls back to the target game's default release profile.
        session.SetArchiveHeader(Platform.GameCube, GameVersion.BFBB, new DateTime(2003, 1, 1), "Wed Jan 01 00:00:00 2003");
        Assert.Equal(Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile, session.FormatProfile);

        // Passing a mismatched-game profile to the constructor also falls back to default.
        var mismatchedSession = new ArchiveSession(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new ArchivePackageMetadata(),
            "test.hip",
            ps2Proto);
        Assert.Equal(Serializer.Create(GameVersion.BFBB, Platform.PlayStation2).Profile, mismatchedSession.FormatProfile);
    }

    [Fact]
    public void DuplicateAssetHosts_PreservesPrototypeFormatProfileAndBinaryLayout()
    {
        var profile = CreatePrototype2001Profile(Platform.PlayStation2);
        byte[] startBytes = Convert.FromHexString(Foo2StartHex);
        byte[] triggerBytes = Convert.FromHexString(Foo2FallTriggerHex);

        var startHost = AssetHost.FromRecord(
            MakeRecord("START", 0xBC44C2B2u, AssetType.Player, 0x2u, startBytes),
            preferEvilHop: true,
            formatProfile: profile);
        var triggerHost = AssetHost.FromRecord(
            MakeRecord("FALLTRIGGER", 0xB0F021A9u, AssetType.Trigger, 0x2u, triggerBytes),
            preferEvilHop: true,
            formatProfile: profile);

        var existingIds = new HashSet<uint> { startHost.AssetID, triggerHost.AssetID };
        var duplicated = AssetService.DuplicateAssetHosts(
            [startHost, triggerHost],
            _ => 0,
            existingIds.Contains,
            updateReferences: false).ToList();

        Assert.Equal(2, duplicated.Count);

        var dupStart = duplicated[0].host;
        Assert.True(dupStart.IsEvilHopBacked);
        Assert.Null(dupStart.LoadDiagnostic);
        Assert.Equal(profile, dupStart.FormatProfile);
        Assert.True(dupStart.TryGetEvilHopAsset<PlayerAsset>(out var dupPlayer));
        Assert.Equal(0x96E7F1D5u, dupPlayer.Physical.ModelId.Value);
        Assert.Equal(startBytes.Length, dupStart.ToAssetRecord().Data.Length);

        var dupTrigger = duplicated[1].host;
        Assert.True(dupTrigger.IsEvilHopBacked);
        Assert.Null(dupTrigger.LoadDiagnostic);
        Assert.Equal(profile, dupTrigger.FormatProfile);
        Assert.True(dupTrigger.TryGetEvilHopAsset<TriggerAsset>(out var dupTrig));
        Assert.Single(dupTrig.Links);
        Assert.Equal(0x85C09C84u, dupTrig.Links[0].DestinationAssetId.Value);
        Assert.Equal(triggerBytes.Length, dupTrigger.ToAssetRecord().Data.Length);
    }

    [Fact]
    public void ClipboardPasteAndTemplatePlacement_PreservePrototypeFormatProfileAndLayout()
    {
        var profile = CreatePrototype2001Profile(Platform.PlayStation2);
        byte[] startBytes = Convert.FromHexString(Foo2StartHex);
        byte[] triggerBytes = Convert.FromHexString(Foo2FallTriggerHex);

        var startHost = AssetHost.FromRecord(
            MakeRecord("START", 0xBC44C2B2u, AssetType.Player, 0x2u, startBytes),
            preferEvilHop: true,
            formatProfile: profile);
        var triggerHost = AssetHost.FromRecord(
            MakeRecord("FALLTRIGGER", 0xB0F021A9u, AssetType.Trigger, 0x2u, triggerBytes),
            preferEvilHop: true,
            formatProfile: profile);

        List<AssetClipboard> clipboardItems = AssetService.AssetHostsToClipboard(
            [startHost, triggerHost],
            Platform.PlayStation2,
            (_, data) => data,
            HeadlessArchiveHost.Instance.Prompts);

        // Direct AssetService.ClipboardToAssetHosts
        var directPasted = AssetService.ClipboardToAssetHosts(
            Platform.PlayStation2,
            GameVersion.N100F,
            updateRefs: false,
            replaceExisting: true,
            _ => false,
            isTemplate: false,
            clipboardItems,
            HeadlessArchiveHost.Instance.Prompts,
            formatProfile: profile);

        Assert.Equal(2, directPasted.Count);
        Assert.All(directPasted, h =>
        {
            Assert.True(h.IsEvilHopBacked);
            Assert.Null(h.LoadDiagnostic);
            Assert.Equal(profile, h.FormatProfile);
        });
        Assert.Equal(startBytes, directPasted[0].ToAssetRecord().Data);
        Assert.Equal(triggerBytes, directPasted[1].ToAssetRecord().Data);

        // Via AssetClipboardAndTemplateCoordinator (PreparePasteHosts & PrepareTemplatePlacementHosts)
        string clipboardJson = JsonConvert.SerializeObject(clipboardItems);
        var coordinator = new AssetClipboardAndTemplateCoordinator(
            getClipboardText: () => clipboardJson,
            setClipboardText: _ => { },
            getUserTemplatesFolder: () => directory,
            getCurrentUserTemplate: () => string.Empty,
            readFileText: _ => string.Empty);

        var pasteResult = coordinator.PreparePasteHosts(
            autoLayers: false,
            selectedLayerIndex: 0,
            platform: Platform.PlayStation2,
            game: GameVersion.N100F,
            updateReferencesOnCopy: false,
            replaceAssetsOnPasteSetting: true,
            containsAsset: _ => false,
            promptOverwrite: () => OverwritePromptChoice.Yes,
            formatProfile: profile);

        Assert.True(pasteResult.Succeeded);
        Assert.Equal(2, pasteResult.Hosts.Count);
        Assert.Equal(profile, pasteResult.Hosts[0].FormatProfile);
        Assert.Equal(startBytes, pasteResult.Hosts[0].ToAssetRecord().Data);
        Assert.Equal(profile, pasteResult.Hosts[1].FormatProfile);
        Assert.Equal(triggerBytes, pasteResult.Hosts[1].ToAssetRecord().Data);

        var templateResult = coordinator.PrepareTemplatePlacementHosts(
            AssetTemplate.Paste_Clipboard,
            new SharpDX.Vector3(10f, 20f, 30f),
            autoLayers: false,
            selectedLayerIndex: 0,
            game: GameVersion.N100F,
            platform: Platform.PlayStation2,
            containsAsset: _ => false,
            formatProfile: profile);

        Assert.True(templateResult.Succeeded);
        Assert.Equal(2, templateResult.Hosts.Count);
        Assert.All(templateResult.Hosts, h =>
        {
            Assert.True(h.IsEvilHopBacked);
            Assert.Null(h.LoadDiagnostic);
            Assert.Equal(profile, h.FormatProfile);
        });
        Assert.Equal(startBytes.Length, templateResult.Hosts[0].ToAssetRecord().Data.Length);
        Assert.Equal(triggerBytes.Length, templateResult.Hosts[1].ToAssetRecord().Data.Length);
    }

    [Fact]
    public void ImportHipAndMakeSimpHosts_PreservePrototypeFormatProfile()
    {
        var profile = CreatePrototype2001Profile(Platform.PlayStation2);
        byte[] startBytes = Convert.FromHexString(Foo2StartHex);
        byte[] triggerBytes = Convert.FromHexString(Foo2FallTriggerHex);

        // Build a prototype source HIP file and load it into an ArchiveContainer.
        byte[] sourceHipBytes = BuildRawPrototype2001Archive(
            new DateTimeOffset(2001, 6, 11, 12, 0, 0, TimeSpan.Zero),
            "Mon Jun 11 12:00:00 2001",
            [
                (0xBC44C2B2u, "PLYR", 0x2u, "START", startBytes),
                (0xB0F021A9u, "TRIG", 0x2u, "FALLTRIGGER", triggerBytes),
            ]);
        string sourceHipPath = Path.Combine(directory, "IMPORT_SOURCE_PROTO.HIP");
        File.WriteAllBytes(sourceHipPath, sourceHipBytes);
        var sourceContainer = ArchiveContainerAdapter.Default.Load(sourceHipPath);
        Assert.NotNull(sourceContainer.FormatProfile);
        Assert.False(sourceContainer.FormatProfile.EntityHasExtendedFields);

        // Import into a target archive; hip.FormatProfile must be used to decode the prototype records.
        var targetArchive = CreatePrototypeArchive(profile, (0x001239ADu, "ENV ", 0x2u, "ENV", Convert.FromHexString(Foo2EnvHex)));
        try
        {
            var importedIds = targetArchive.Transformer.ImportHip(sourceContainer, forceOverwrite: true).ToList();

            Assert.Contains(0xBC44C2B2u, importedIds);
            Assert.Contains(0xB0F021A9u, importedIds);

            var importedStart = targetArchive.GetHost(0xBC44C2B2u);
            var importedTrigger = targetArchive.GetHost(0xB0F021A9u);
            Assert.True(importedStart.IsEvilHopBacked);
            Assert.Equal(profile, importedStart.FormatProfile);
            Assert.Equal(startBytes, importedStart.ToAssetRecord().Data);
            Assert.True(importedTrigger.IsEvilHopBacked);
            Assert.Equal(profile, importedTrigger.FormatProfile);
            Assert.Equal(triggerBytes, importedTrigger.ToAssetRecord().Data);

            // When source container has FormatProfile == null, ImportHip falls back to session.FormatProfile.
            var noProfileContainer = new ArchiveContainer(
                game: GameVersion.N100F,
                platform: Platform.PlayStation2,
                package: new ArchivePackageMetadata(),
                assets: [MakeRecord("FALLCAM", 0x85C09C84u, AssetType.Camera, 0x2u, Convert.FromHexString(Foo2FallCamHex))],
                layers: [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [0x85C09C84u] }],
                formatProfile: null);
            targetArchive.Transformer.ImportHip(noProfileContainer, forceOverwrite: true);
            var importedCam = targetArchive.GetHost(0x85C09C84u);
            Assert.True(importedCam.IsEvilHopBacked);
            Assert.Equal(profile, importedCam.FormatProfile);
            Assert.Equal(Convert.FromHexString(Foo2FallCamHex), importedCam.ToAssetRecord().Data);

            // MakeSimpHosts preserves session.FormatProfile on newly created SIMP hosts.
            var dummyModelHost = AssetHost.FromRecord(
                MakeRecord("TEST_MODEL.dff", AssetRecord.BKDRHash("TEST_MODEL.dff"), AssetType.Model, 0x2u, [1, 2, 3, 4]),
                preferEvilHop: true,
                formatProfile: profile);
            var simpHosts = targetArchive.Transformer.MakeSimpHosts([dummyModelHost], visible: true, solid: true, ledgeGrabSimps: false);
            Assert.Single(simpHosts);
            Assert.Equal(profile, simpHosts[0].FormatProfile);
        }
        finally
        {
            targetArchive.Dispose();
        }
    }

    [Fact]
    public void ApplyBakeScaleLocal_PreservesModelHostPrototypeFormatProfile()
    {
        var profile = CreatePrototype2001Profile(Platform.PlayStation2);
        var archive = CreatePrototypeArchive(profile, (0xBC44C2B2u, "PLYR", 0x2u, "START", Convert.FromHexString(Foo2StartHex)));
        try
        {
            var minf = new ModelInfoAsset
            {
                Id = new AssetId(AssetRecord.BKDRHash("PROTO_MINF")),
                Name = "PROTO_MINF",
                FileName = "",
            };
            var modelHost = AssetHost.FromEvilHop(
                minf,
                GameVersion.N100F,
                Platform.PlayStation2,
                formatProfile: profile);
            archive.AddNewAssetHost(modelHost, 0);

            uint scaledId = ArchiveModelTransformer.ApplyBakeScaleLocal(archive, modelHost, new SharpDX.Vector3(2f, 3f, 4f));

            Assert.NotEqual(modelHost.AssetID, scaledId);
            Assert.True(archive.TryGetHost(scaledId, out var scaledHost));
            Assert.True(scaledHost.IsEvilHopBacked);
            Assert.Null(scaledHost.LoadDiagnostic);
            Assert.Equal(profile, scaledHost.FormatProfile);
            Assert.True(scaledHost.TryGetEvilHopAsset<ModelInfoAsset>(out var scaledMinf));
            Assert.Contains(scaledMinf.Parameters, p => (uint)p.HashId == (uint)EMinfParamType.ScaleModel);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void LegacyAssetAdditionAndGroupCreation_PreservePrototypeFormatProfile()
    {
        var profile = CreatePrototype2001Profile(Platform.PlayStation2);
        var archive = CreatePrototypeArchive(profile, (0xBC44C2B2u, "PLYR", 0x2u, "START", Convert.FromHexString(Foo2StartHex)));
        try
        {
            // Legacy asset added via Archive.AddNewAsset
            var legacyGroup = (AssetGRUP)AssetFactory.GenerateTemplate(
                GameVersion.N100F,
                Platform.PlayStation2,
                archive.ContainsAsset,
                AssetTemplate.Group,
                "PROTO_GROUP")[0];
            archive.AddNewAsset(legacyGroup, 0);

            Assert.True(archive.TryGetHost(legacyGroup.assetID, out var groupHost));
            Assert.Equal(profile, groupHost.FormatProfile);

            // Direct CreateAssetHostForStorage(Asset, GameVersion, Platform, FormatProfile)
            var createdHost = Archive.CreateAssetHostForStorage(legacyGroup, GameVersion.N100F, Platform.PlayStation2, profile);
            Assert.Equal(profile, createdHost.FormatProfile);

            // ArchiveEditor.CreateGroupHost forwards archive.FormatProfile
            var editorGroupHost = ArchiveEditor.CreateGroupHost(archive, 0, [0xBC44C2B2u]);
            Assert.Equal(profile, editorGroupHost.FormatProfile);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void TableAssetManager_PreservesPrototypeFormatProfileOnCreateAndMerge()
    {
        var profile = CreatePrototype2001Profile(Platform.PlayStation2);
        var archive = CreatePrototypeArchive(profile, (0xBC44C2B2u, "PLYR", 0x2u, "START", Convert.FromHexString(Foo2StartHex)));
        try
        {
            // Creating a typed table host (SNDI) via TableManager retains session.FormatProfile
            var targetSndiHost = archive.TableManager.GetSNDIHost(create: true);
            Assert.NotNull(targetSndiHost);
            Assert.True(targetSndiHost.IsEvilHopBacked);
            Assert.Equal(profile, targetSndiHost.FormatProfile);

            // Merging a legacy-backed incoming SNDI host exercises MergeHostIntoTarget's AssetHost.FromRecord path
            // and forwards incomingHost.FormatProfile ?? session.FormatProfile.
            var incomingLegacySndi = (AssetSNDI_PS2)AssetFactory.GenerateTemplate(
                GameVersion.N100F,
                Platform.PlayStation2,
                _ => false,
                AssetTemplate.Sound_Info,
                "INCOMING_SNDI")[0];
            incomingLegacySndi.SetGame(GameVersion.N100F);
            incomingLegacySndi.Entries_SND =
            [
                new EntrySoundInfo_PS2
                {
                    SoundAssetID = 0x11111111u,
                    DataSize = 16,
                    SampleRate = 22050,
                    TrackName = "PROTO_SFX_1"
                }
            ];

            var incomingHost = AssetHost.FromLegacy(incomingLegacySndi, Platform.PlayStation2, incomingLegacySndi.alignment, profile);
            Assert.True(archive.TableManager.TryMergeHost(incomingHost));
            Assert.Equal(profile, targetSndiHost.FormatProfile);
            Assert.True(targetSndiHost.TryGetEvilHopAsset<SoundInfoAsset>(out var mergedSndi));
            Assert.Contains(mergedSndi.Effects, e => e.SoundAssetId.Value == 0x11111111u);

            // Merging an incoming legacy host without an explicit FormatProfile falls back to session.FormatProfile.
            var incomingLegacySndi2 = (AssetSNDI_PS2)AssetFactory.GenerateTemplate(
                GameVersion.N100F,
                Platform.PlayStation2,
                _ => false,
                AssetTemplate.Sound_Info,
                "INCOMING_SNDI_2")[0];
            incomingLegacySndi2.SetGame(GameVersion.N100F);
            incomingLegacySndi2.Entries_SND =
            [
                new EntrySoundInfo_PS2
                {
                    SoundAssetID = 0x22222222u,
                    DataSize = 16,
                    SampleRate = 22050,
                    TrackName = "PROTO_SFX_2"
                }
            ];
            var incomingHostNoProfile = AssetHost.FromLegacy(incomingLegacySndi2, Platform.PlayStation2, incomingLegacySndi2.alignment);
            Assert.True(archive.TableManager.TryMergeHost(incomingHostNoProfile));
            Assert.Contains(mergedSndi.Effects, e => e.SoundAssetId.Value == 0x22222222u);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void AssetAddedAction_UndoAndRedo_PreservePrototypeFormatProfileAndLayout()
    {
        var profile = CreatePrototype2001Profile(Platform.PlayStation2);
        byte[] startBytes = Convert.FromHexString(Foo2StartHex);

        var session = new ArchiveSession(
            Platform.PlayStation2,
            GameVersion.N100F,
            new DateTime(2001, 6, 11),
            "Mon Jun 11 12:00:00 2001",
            profile);
        var repository = new AssetRepository(Platform.PlayStation2);

        var startHost = AssetHost.FromRecord(
            MakeRecord("START", 0xBC44C2B2u, AssetType.Player, 0x2u, startBytes),
            preferEvilHop: true,
            formatProfile: profile);
        repository.AddHost(startHost);

        var action = new AssetAddedAction(session, repository, startHost, assetRemoved: false);

        action.Undo();
        Assert.False(repository.Contains(startHost.AssetID));

        action.Redo();
        Assert.True(repository.TryGetHost(startHost.AssetID, out var restoredHost));
        Assert.True(restoredHost.IsEvilHopBacked);
        Assert.Null(restoredHost.LoadDiagnostic);
        Assert.Equal(profile, restoredHost.FormatProfile);
        Assert.True(restoredHost.TryGetEvilHopAsset<PlayerAsset>(out var restoredPlayer));
        Assert.Equal(0x96E7F1D5u, restoredPlayer.Physical.ModelId.Value);
        Assert.Equal(startBytes, restoredHost.ToAssetRecord().Data);
    }

    private sealed class StubEditPackPromptService(ArchiveHeaderEditResult? editResult) : IArchivePromptService
    {
        public void ShowMessage(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.None) { }
        public bool Confirm(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.Question) => true;
        public ArchiveHeaderEditResult? PromptEditArchiveHeader(Platform currentPlatform, GameVersion currentGame, int currentCreatedDate, string currentCreatedDateString) => editResult;
        public byte[] PromptChangeRenderWareVersion(string assetName, byte[] data, ref RenderWareFile.RWVersion? targetVersion, ref bool rememberForAll) => data;
    }

    private sealed class StubEditPackArchiveHost(ArchiveHeaderEditResult? editResult) : IArchiveHost
    {
        public IArchivePromptService Prompts { get; } = new StubEditPackPromptService(editResult);
        public IArchiveWorkspaceHost Workspace => HeadlessArchiveHost.Instance.Workspace;
        public IArchiveDisplaySink Display => HeadlessArchiveHost.Instance.Display;
        public IRaycastProvider Raycast => HeadlessArchiveHost.Instance.Raycast;
        public IUndoTransactionHost Undo => HeadlessArchiveHost.Instance.Undo;
        public IResourcePathProvider Resources => HeadlessArchiveHost.Instance.Resources;
    }

    [Fact]
    public void AssetHost_SetArchiveTarget_ExplicitFormatProfileRebindsSameGameAndPlatformAndNotifies()
    {
        var protoProfile = CreatePrototype2001Profile(Platform.PlayStation2);
        var retailProfile = Serializer.Create(GameVersion.N100F, Platform.PlayStation2).Profile;

        var player = new PlayerAsset
        {
            Id = new AssetId(0xBC44C2B2u),
            Name = "START",
            Position = new Vector3(10f, 20f, 30f),
            Scale = Vector3.One,
            EntityFlags = EntityFlags.Visible,
        };
        player.Physical.BaseType = 3;
        player.Physical.ModelId = new AssetId(0x96E7F1D5u);

        var host = AssetHost.FromEvilHop(player, GameVersion.N100F, Platform.PlayStation2, formatProfile: retailProfile);
        byte[] retailBytes = host.ToAssetRecord().Data;
        byte[] expectedProtoBytes = AssetCodec.Write(player, protoProfile);
        Assert.NotEqual(retailBytes.Length, expectedProtoBytes.Length);
        Assert.Equal(52, expectedProtoBytes.Length);

        var changedProps = new List<string>();
        host.PropertyChanged += (_, e) => changedProps.Add(e.PropertyName);

        // Same Game and Platform, different explicit FormatProfile -> must rebind and raise PropertyChanged(FormatProfile).
        host.SetArchiveTarget(GameVersion.N100F, Platform.PlayStation2, protoProfile);
        Assert.Equal(protoProfile, host.FormatProfile);
        Assert.Contains(nameof(AssetHost.FormatProfile), changedProps);
        Assert.Equal(expectedProtoBytes, host.ToAssetRecord().Data);

        // Re-applying identical target and profile should not raise redundant PropertyChanged.
        changedProps.Clear();
        host.SetArchiveTarget(GameVersion.N100F, Platform.PlayStation2, protoProfile);
        Assert.Empty(changedProps);

        // Rebinding back to retail profile with same Game and Platform updates FormatProfile and writes retail bytes.
        host.SetArchiveTarget(GameVersion.N100F, Platform.PlayStation2, retailProfile);
        Assert.Equal(retailProfile, host.FormatProfile);
        Assert.Contains(nameof(AssetHost.FormatProfile), changedProps);
        Assert.Equal(retailBytes, host.ToAssetRecord().Data);
    }

    [Fact]
    public void Archive_AddMultipleAssetHostsAndAssets_RebindToPrototypeFormatProfile()
    {
        var protoProfile = CreatePrototype2001Profile(Platform.PlayStation2);
        var retailProfile = Serializer.Create(GameVersion.N100F, Platform.PlayStation2).Profile;

        var archive = CreatePrototypeArchive(protoProfile, (0x001239ADu, "ENV ", 0x2u, "ENV", Convert.FromHexString(Foo2EnvHex)));
        try
        {
            var retailPlayer = new PlayerAsset
            {
                Id = new AssetId(0xBC44C2B2u),
                Name = "START",
                Position = new Vector3(49.5f, 44.6f, 83.6f),
                Scale = Vector3.One,
                EntityFlags = EntityFlags.Visible,
            };
            retailPlayer.Physical.BaseType = 3;
            retailPlayer.Physical.ModelId = new AssetId(0x96E7F1D5u);

            var retailHost = AssetHost.FromEvilHop(retailPlayer, GameVersion.N100F, Platform.PlayStation2, formatProfile: retailProfile);
            Assert.Equal(retailProfile, retailHost.FormatProfile);

            var addedHosts = archive.AddMultipleAssetHosts([retailHost], 0, overwrite: true);
            Assert.Single(addedHosts);
            var pastedHost = archive.GetHost(0xBC44C2B2u);
            Assert.Equal(protoProfile, pastedHost.FormatProfile);
            Assert.Equal(AssetCodec.Write(retailPlayer, protoProfile), pastedHost.ToAssetRecord().Data);
            Assert.Equal(52, pastedHost.ToAssetRecord().Data.Length);

            var legacyGroup = (AssetGRUP)AssetFactory.GenerateTemplate(
                GameVersion.N100F,
                Platform.PlayStation2,
                archive.ContainsAsset,
                AssetTemplate.Group,
                "PASTED_LEGACY_GROUP")[0];
            archive.AddMultipleAssets([legacyGroup], 0, overwrite: true);
            Assert.True(archive.TryGetHost(legacyGroup.assetID, out var pastedGroupHost));
            Assert.Equal(protoProfile, pastedGroupHost.FormatProfile);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void ArchiveTransformer_ImportHipAndEditPack_RebindHostsToSessionFormatProfile()
    {
        var protoPs2 = CreatePrototype2001Profile(Platform.PlayStation2);
        var retailPs2 = Serializer.Create(GameVersion.N100F, Platform.PlayStation2).Profile;

        // Build a retail N100F source container whose PlayerAsset is encoded with retail extended layout.
        var retailPlayer = new PlayerAsset
        {
            Id = new AssetId(0xBC44C2B2u),
            Name = "START",
            Position = new Vector3(12f, 34f, 56f),
            Scale = Vector3.One,
            EntityFlags = EntityFlags.Visible,
        };
        retailPlayer.Physical.BaseType = 3;
        retailPlayer.Physical.ModelId = new AssetId(0x96E7F1D5u);
        byte[] retailBytes = AssetCodec.Write(retailPlayer, retailPs2);
        byte[] expectedProtoBytes = AssetCodec.Write(retailPlayer, protoPs2);
        Assert.NotEqual(retailBytes.Length, expectedProtoBytes.Length);

        var retailContainer = new ArchiveContainer(
            game: GameVersion.N100F,
            platform: Platform.PlayStation2,
            package: new ArchivePackageMetadata(),
            assets: [MakeRecord("START", 0xBC44C2B2u, AssetType.Player, 0x2u, retailBytes)],
            layers: [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [0xBC44C2B2u] }],
            formatProfile: retailPs2);

        var targetArchive = CreatePrototypeArchive(protoPs2, (0x001239ADu, "ENV ", 0x2u, "ENV", Convert.FromHexString(Foo2EnvHex)));
        try
        {
            var importedIds = targetArchive.Transformer.ImportHip(retailContainer, forceOverwrite: true).ToList();
            Assert.Contains(0xBC44C2B2u, importedIds);

            var importedHost = targetArchive.GetHost(0xBC44C2B2u);
            Assert.True(importedHost.IsEvilHopBacked);
            Assert.Equal(protoPs2, importedHost.FormatProfile);
            Assert.True(importedHost.TryGetEvilHopAsset<PlayerAsset>(out var decodedPlayer));
            AssertVector3Close(12f, 34f, 56f, decodedPlayer.Position);
            Assert.Equal(expectedProtoBytes, importedHost.ToAssetRecord().Data);
        }
        finally
        {
            targetArchive.Dispose();
        }

        // Verify EditPack propagates session.FormatProfile to hosts (even when a host previously had a stale retail profile).
        var editResult = new ArchiveHeaderEditResult(
            Platform.GameCube,
            GameVersion.N100F,
            new DateTime(2001, 6, 11, 12, 0, 0, DateTimeKind.Utc),
            "Mon Jun 11 12:00:00 2001");
        var stubHost = new StubEditPackArchiveHost(editResult);
        var editArchive = new Archive(
            Platform.PlayStation2,
            GameVersion.N100F,
            new DateTime(2001, 6, 11, 12, 0, 0, DateTimeKind.Utc),
            "Mon Jun 11 12:00:00 2001",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: stubHost,
            formatProfile: protoPs2);
        try
        {
            editArchive.AddLayer(LayerType.Default);
            var staleHost = AssetHost.FromEvilHop(retailPlayer, GameVersion.N100F, Platform.PlayStation2, formatProfile: retailPs2);
            editArchive.AddNewAssetHost(staleHost, 0);

            Assert.True(editArchive.Transformer.EditPack(out _));

            var expectedProtoGc = protoPs2 with { Platform = Platform.GameCube };
            Assert.Equal(expectedProtoGc, editArchive.FormatProfile);
            Assert.Equal(expectedProtoGc, staleHost.FormatProfile);
            var gcBytes = staleHost.ToAssetRecord().Data;
            Assert.Equal(52, gcBytes.Length);
            Assert.Equal(new byte[] { 0xBC, 0x44, 0xC2, 0xB2 }, gcBytes.Take(4).ToArray());
        }
        finally
        {
            editArchive.Dispose();
        }
    }

    [Fact]
    public void ArchiveService_BuildContainer_SaveAndExportToIni_PreservePrototypeFormatProfile()
    {
        var protoProfile = CreatePrototype2001Profile(Platform.PlayStation2);
        byte[] startBytes = Convert.FromHexString(Foo2StartHex);
        byte[] triggerBytes = Convert.FromHexString(Foo2FallTriggerHex);

        var session = new ArchiveSession(
            Platform.PlayStation2,
            GameVersion.N100F,
            new DateTime(2001, 6, 11, 12, 0, 0, DateTimeKind.Utc),
            "Mon Jun 11 12:00:00 2001",
            protoProfile);
        var layers = new LayerRepository(autoLayers: true);

        var startHost = AssetHost.FromRecord(
            MakeRecord("START", 0xBC44C2B2u, AssetType.Player, 0x2u, startBytes),
            preferEvilHop: true,
            formatProfile: protoProfile);

        var hostContainer = ArchiveService.BuildContainer(session, [startHost], layers);
        Assert.Equal(protoProfile, hostContainer.FormatProfile);
        Assert.Equal(startBytes, hostContainer.Assets.Single().Data);

        var legacyGroup = (AssetGRUP)AssetFactory.GenerateTemplate(
            GameVersion.N100F,
            Platform.PlayStation2,
            _ => false,
            AssetTemplate.Group,
            "BUILD_LEGACY_GROUP")[0];
        var legacyContainer = ArchiveService.BuildContainer(session, [legacyGroup], layers);
        Assert.Equal(protoProfile, legacyContainer.FormatProfile);
        Assert.All(legacyContainer.AssetHosts, h => Assert.Equal(protoProfile, h.FormatProfile));

        var archive = CreatePrototypeArchive(
            protoProfile,
            (0xBC44C2B2u, "PLYR", 0x2u, "START", startBytes),
            (0xB0F021A9u, "TRIG", 0x2u, "FALLTRIGGER", triggerBytes));
        try
        {
            string savedPath = Path.Combine(directory, "SAVED_BUILD_CONTAINER_PROTO.HIP");
            archive.Save(savedPath);

            var reopened = Archive.Open(savedPath, new ArchiveOpenOptions
            {
                Subscriptions = false,
                KnownPlatform = Platform.PlayStation2
            });
            try
            {
                Assert.Empty(reopened.Errors);
                Assert.Equal(protoProfile, reopened.Archive.FormatProfile);
                Assert.Equal(startBytes, reopened.Archive.GetHost(0xBC44C2B2u).ToAssetRecord().Data);
                Assert.Equal(triggerBytes, reopened.Archive.GetHost(0xB0F021A9u).ToAssetRecord().Data);
            }
            finally
            {
                reopened.Archive.Dispose();
            }

            string iniDir = Path.Combine(directory, "INI_EXPORT_PROTO");
            Directory.CreateDirectory(iniDir);
            archive.ExportToIni(iniDir);

            string iniFile = Path.Combine(iniDir, "Settings.ini");
            Assert.True(File.Exists(iniFile));
            string iniText = File.ReadAllText(iniFile);
            Assert.Contains("IniVersion=2", iniText);
            Assert.Contains("FormatProfile.StreamDataHasPaddingField=False", iniText);
            Assert.Contains("FormatProfile.EntityHasExtendedFields=False", iniText);
            Assert.Contains("FormatProfile.LinkHasExtendedFields=False", iniText);
            Assert.Contains("FormatProfile.TriggerHasDirectionAndFlags=False", iniText);
            Assert.Contains("FormatProfile.CameraHasExtendedFields=False", iniText);
            Assert.Contains("FormatProfile.AnimationTableHasStateSpeed=False", iniText);
            Assert.Contains("FormatProfile.EnvironmentHasExtendedFields=False", iniText);
            Assert.Contains("FormatProfile.NPCHasExtendedFields=False", iniText);

            var loadedIni = ArchiveContainerAdapter.Default.LoadFromIni(iniFile);
            Assert.Empty(loadedIni.Diagnostics);
            Assert.Equal(protoProfile with { Platform = null }, loadedIni.FormatProfile);
            var iniStart = Assert.Single(loadedIni.Assets, a => a.AssetID == 0xBC44C2B2u);
            var iniTrigger = Assert.Single(loadedIni.Assets, a => a.AssetID == 0xB0F021A9u);
            Assert.Equal(startBytes, iniStart.Data);
            Assert.Equal(triggerBytes, iniTrigger.Data);

            // Verify INI import decodes prototype payloads via the restored FormatProfile.
            var importTarget = CreatePrototypeArchive(protoProfile, (0x001239ADu, "ENV ", 0x2u, "ENV", Convert.FromHexString(Foo2EnvHex)));
            try
            {
                var importedIds = importTarget.Transformer.ImportHip(iniFile, forceOverwrite: true).ToList();
                Assert.Contains(0xBC44C2B2u, importedIds);
                Assert.Contains(0xB0F021A9u, importedIds);
                Assert.Equal(protoProfile, importTarget.GetHost(0xBC44C2B2u).FormatProfile);
                Assert.Equal(startBytes, importTarget.GetHost(0xBC44C2B2u).ToAssetRecord().Data);
                Assert.Equal(triggerBytes, importTarget.GetHost(0xB0F021A9u).ToAssetRecord().Data);
            }
            finally
            {
                importTarget.Dispose();
            }

            // Open Archive directly from loaded INI container (assigning Platform after LoadFromIni for N100F),
            // save to binary HIP, verify STRM padding is stripped, and reopen cleanly.
            loadedIni.Platform = Platform.PlayStation2;
            Assert.Equal(protoProfile, loadedIni.FormatProfile);

            var iniArchive = new Archive(loadedIni, iniFile, subscriptions: false, out List<AssetError> iniOpenErrors);
            try
            {
                Assert.Empty(iniOpenErrors);
                Assert.Equal(protoProfile, iniArchive.FormatProfile);

                var iniStartHost = iniArchive.GetHost(0xBC44C2B2u);
                Assert.True(iniStartHost.TryGetEvilHopAsset<PlayerAsset>(out var iniDecodedStart));
                Assert.Equal(0x96E7F1D5u, iniDecodedStart.Physical.ModelId.Value);

                var iniTriggerHost = iniArchive.GetHost(0xB0F021A9u);
                Assert.True(iniTriggerHost.TryGetEvilHopAsset<TriggerAsset>(out var iniDecodedTrigger));
                Assert.Single(iniDecodedTrigger.Links);
                Assert.Equal(0x85C09C84u, iniDecodedTrigger.Links[0].DestinationAssetId.Value);

                string savedFromIniPath = Path.Combine(directory, "SAVED_FROM_INI_PROTO.HIP");
                iniArchive.Save(savedFromIniPath);

                using (var savedStream = File.OpenRead(savedFromIniPath))
                {
                    var resniff = Serializer.Sniff(savedStream);
                    Assert.NotNull(resniff.Profile);
                    Assert.Equal(GameVersion.N100F, resniff.Profile.Game);
                    Assert.False(resniff.Profile.StreamDataHasPaddingField);
                }

                var reopenedFromIni = Archive.Open(savedFromIniPath, new ArchiveOpenOptions
                {
                    Subscriptions = false,
                    KnownPlatform = Platform.PlayStation2
                });
                try
                {
                    Assert.Empty(reopenedFromIni.Errors);
                    Assert.Equal(protoProfile, reopenedFromIni.Archive.FormatProfile);
                    Assert.Equal(startBytes, reopenedFromIni.Archive.GetHost(0xBC44C2B2u).ToAssetRecord().Data);
                    Assert.Equal(triggerBytes, reopenedFromIni.Archive.GetHost(0xB0F021A9u).ToAssetRecord().Data);
                }
                finally
                {
                    reopenedFromIni.Archive.Dispose();
                }
            }
            finally
            {
                iniArchive.Dispose();
            }
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void ArchiveComparer_CreateDeltaArchive_PreservesDestinationPrototypeFormatProfile()
    {
        var protoProfile = CreatePrototype2001Profile(Platform.PlayStation2);
        byte[] envBytes = Convert.FromHexString(Foo2EnvHex);
        byte[] startBytes = Convert.FromHexString(Foo2StartHex);
        byte[] triggerBytes = Convert.FromHexString(Foo2FallTriggerHex);

        // Verify optional FormatProfile on new Archive constructor (explicit custom vs omitted retail default).
        var defaultArchive = new Archive(
            Platform.PlayStation2,
            GameVersion.N100F,
            new DateTime(2001, 6, 11, 12, 0, 0, DateTimeKind.Utc),
            "Mon Jun 11 12:00:00 2001",
            autoLayers: true,
            addDefaultAssets: false,
            subscriptions: false);
        try
        {
            Assert.Equal(Serializer.Create(GameVersion.N100F, Platform.PlayStation2).Profile, defaultArchive.FormatProfile);
        }
        finally
        {
            defaultArchive.Dispose();
        }

        var source = CreatePrototypeArchive(protoProfile, (0x001239ADu, "ENV ", 0x2u, "ENV", envBytes));
        var destination = CreatePrototypeArchive(
            protoProfile,
            (0x001239ADu, "ENV ", 0x2u, "ENV", envBytes),
            (0xBC44C2B2u, "PLYR", 0x2u, "START", startBytes),
            (0xB0F021A9u, "TRIG", 0x2u, "FALLTRIGGER", triggerBytes));

        try
        {
            using var disposableDelta = new DisposableArchive(ArchiveComparer.CreateDeltaArchive(source, destination));
            var delta = disposableDelta.Archive;
            Assert.Equal(protoProfile, delta.FormatProfile);
            Assert.Equal(protoProfile, delta.GetHost(0xBC44C2B2u).FormatProfile);
            Assert.Equal(protoProfile, delta.GetHost(0xB0F021A9u).FormatProfile);

            string deltaPath = Path.Combine(directory, "DELTA_PROTO.HIP");
            delta.Save(deltaPath);

            var reopenedDelta = Archive.Open(deltaPath, new ArchiveOpenOptions
            {
                Subscriptions = false,
                KnownPlatform = Platform.PlayStation2
            });
            try
            {
                Assert.Empty(reopenedDelta.Errors);
                Assert.Equal(protoProfile, reopenedDelta.Archive.FormatProfile);
                Assert.Equal(startBytes, reopenedDelta.Archive.GetHost(0xBC44C2B2u).ToAssetRecord().Data);
                Assert.Equal(triggerBytes, reopenedDelta.Archive.GetHost(0xB0F021A9u).ToAssetRecord().Data);
            }
            finally
            {
                reopenedDelta.Archive.Dispose();
            }

            // Snapshot-based CreateDeltaArchive also preserves destination FormatProfile.
            var sourceSnap = ArchiveComparisonSnapshot.Capture(source);
            var destSnap = ArchiveComparisonSnapshot.Capture(destination);
            using var disposableSnapDelta = new DisposableArchive(ArchiveComparer.CreateDeltaArchive(sourceSnap, destSnap));
            Assert.Equal(protoProfile, disposableSnapDelta.Archive.FormatProfile);
            Assert.Equal(startBytes, disposableSnapDelta.Archive.GetHost(0xBC44C2B2u).ToAssetRecord().Data);
        }
        finally
        {
            source.Dispose();
            destination.Dispose();
        }
    }

    private sealed class DisposableArchive(Archive archive) : IDisposable
    {
        public Archive Archive { get; } = archive;
        public void Dispose() => Archive.Dispose();
    }

    [Fact]
    public void RandomizableArchive_CreateAssetHostAndPlaceTemplateHost_PreservePrototypeFormatProfile()
    {
        var protoProfile = CreatePrototype2001Profile(Platform.PlayStation2);
        var retailProfile = Serializer.Create(GameVersion.N100F, Platform.PlayStation2).Profile;

        byte[] protoHipBytes = BuildRawPrototype2001Archive(
            new DateTimeOffset(2001, 6, 11, 12, 0, 0, TimeSpan.Zero),
            "Mon Jun 11 12:00:00 2001",
            [
                (0xBC44C2B2u, "PLYR", 0x2u, "START", Convert.FromHexString(Foo2StartHex)),
            ]);
        string protoHipPath = Path.Combine(directory, "RANDO_PROTO.HIP");
        File.WriteAllBytes(protoHipPath, protoHipBytes);

        var randomizable = RandomizableArchive.Open(protoHipPath, new ArchiveOpenOptions
        {
            Subscriptions = false,
            KnownPlatform = Platform.PlayStation2
        });
        try
        {
            Assert.Equal(protoProfile, randomizable.FormatProfile);

            // 1. PlaceTemplateHost uses FormatProfile for generated EvilHop template hosts.
            var placedPlat = randomizable.PlaceTemplateHost(AssetTemplate.Platform, "RANDO_PROTO_PLAT");
            Assert.True(placedPlat.IsEvilHopBacked);
            Assert.Equal(protoProfile, placedPlat.FormatProfile);
            Assert.True(placedPlat.TryGetEvilHopAsset<PlatformAsset>(out var platAsset));
            byte[] platProtoBytes = AssetCodec.Write(platAsset, protoProfile);
            byte[] platRetailBytes = AssetCodec.Write(platAsset, retailProfile);
            Assert.NotEqual(platProtoBytes.Length, platRetailBytes.Length);
            Assert.Equal(platProtoBytes, placedPlat.ToAssetRecord().Data);

            // 2. CreateAssetHost (exercised via GetAssetHost -> EnsurePreferredHost on a legacy-backed host) preserves FormatProfile.
            var legacyTimr = (AssetTIMR)AssetFactory.GenerateTemplate(
                GameVersion.N100F,
                Platform.PlayStation2,
                randomizable.ContainsAsset,
                AssetTemplate.Timer,
                "RANDO_LEGACY_TIMR")[0];
            legacyTimr.SetGame(GameVersion.N100F);
            var legacyHost = AssetHost.FromLegacy(legacyTimr, Platform.PlayStation2, legacyTimr.alignment);
            randomizable.AddNewAssetHost(legacyHost, -1);

            var upgradedHost = randomizable.GetAssetHost(legacyTimr.assetID);
            Assert.True(upgradedHost.IsEvilHopBacked);
            Assert.Equal(protoProfile, upgradedHost.FormatProfile);
            Assert.True(upgradedHost.TryGetEvilHopAsset<TimerAsset>(out var timrAsset));
            Assert.Equal(AssetCodec.Write(timrAsset, protoProfile), upgradedHost.ToAssetRecord().Data);
        }
        finally
        {
            randomizable.Dispose();
        }
    }

    [Fact]
    public void Incredibles_Prototype20040719_ExportToIni_LoadFromIni_SaveAndReopen_PreserveFormatProfile()
    {
        FormatProfile retailProfile = Serializer.Create(GameVersion.Incredibles, Platform.GameCube).Profile;
        Assert.True(retailProfile.UIHasForceAlphaWrite);
        Assert.True(retailProfile.FlameEmitterHasSound);

        FormatProfile protoProfile = retailProfile with
        {
            UIHasForceAlphaWrite = false,
            FlameEmitterHasSound = false,
        };

        uint uiBoxId = AssetRecord.BKDRHash("PROTO_UIBOX");
        var uiBoxTemplate = new AssetRecord
        {
            AssetID = uiBoxId,
            AssetName = "PROTO_UIBOX",
            AssetType = AssetType.Dynamic,
            AssetKind = AssetKind.FromDynamic(DynamicKind.UIBox),
            Game = GameVersion.Incredibles,
            Platform = Platform.GameCube,
        };
        Assert.True(EvilHopStoragePolicy.TryCreateDefaultEvilHopRecord(
            uiBoxTemplate, GameVersion.Incredibles, Platform.GameCube, out AssetRecord uiBoxRecord, protoProfile));
        var uiBoxHost = AssetHost.FromRecord(uiBoxRecord, preferEvilHop: true, formatProfile: protoProfile);
        var uiBox = Assert.IsType<UIBoxDynamicAsset>(uiBoxHost.EvilHopAsset);
        uiBox.Physical.BorderWidth = 12.5f;
        byte[] uiBoxBytes = AssetCodec.Write(uiBox, protoProfile);
        uiBoxRecord = uiBoxRecord with { Data = uiBoxBytes, FileSize = uiBoxBytes.Length };

        uint flameId = AssetRecord.BKDRHash("PROTO_FLAME");
        var flameTemplate = new AssetRecord
        {
            AssetID = flameId,
            AssetName = "PROTO_FLAME",
            AssetType = AssetType.Dynamic,
            AssetKind = AssetKind.FromDynamic(DynamicKind.FlameEmitter),
            Game = GameVersion.Incredibles,
            Platform = Platform.GameCube,
        };
        Assert.True(EvilHopStoragePolicy.TryCreateDefaultEvilHopRecord(
            flameTemplate, GameVersion.Incredibles, Platform.GameCube, out AssetRecord flameRecord, protoProfile));
        var flameHost = AssetHost.FromRecord(flameRecord, preferEvilHop: true, formatProfile: protoProfile);
        var flame = Assert.IsType<FlameEmitterDynamicAsset>(flameHost.EvilHopAsset);
        flame.Physical.Location = new Vector3(10f, 20f, 30f);
        byte[] flameBytes = AssetCodec.Write(flame, protoProfile);
        flameRecord = flameRecord with { Data = flameBytes, FileSize = flameBytes.Length };

        var sourceArchive = new Archive(
            Platform.GameCube,
            GameVersion.Incredibles,
            new DateTime(2004, 7, 19, 12, 0, 0, DateTimeKind.Utc),
            "Mon Jul 19 12:00:00 2004",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            formatProfile: protoProfile);
        try
        {
            sourceArchive.AddLayer(LayerType.Default);
            sourceArchive.AddNewAssetHost(AssetHost.FromRecord(uiBoxRecord, preferEvilHop: true, formatProfile: protoProfile), 0);
            sourceArchive.AddNewAssetHost(AssetHost.FromRecord(flameRecord, preferEvilHop: true, formatProfile: protoProfile), 0);

            string iniDir = Path.Combine(directory, "INCREDIBLES_PROTO_INI");
            sourceArchive.ExportToIni(iniDir);

            string iniPath = Path.Combine(iniDir, "Settings.ini");
            string iniText = File.ReadAllText(iniPath);
            Assert.Contains("IniVersion=2", iniText);
            Assert.Contains("FormatProfile.UIHasForceAlphaWrite=False", iniText);
            Assert.Contains("FormatProfile.FlameEmitterHasSound=False", iniText);

            var loadedIni = ArchiveContainerAdapter.Default.LoadFromIni(iniPath);
            Assert.Empty(loadedIni.Diagnostics);
            Assert.Equal(GameVersion.Incredibles, loadedIni.Game);
            Assert.Equal(Platform.GameCube, loadedIni.Platform);
            Assert.Equal(protoProfile, loadedIni.FormatProfile);

            var iniArchive = new Archive(loadedIni, iniPath, subscriptions: false, out List<AssetError> openErrors);
            try
            {
                Assert.Empty(openErrors);
                Assert.Equal(protoProfile, iniArchive.FormatProfile);

                var loadedUiBoxHost = iniArchive.GetHost(uiBoxId);
                Assert.True(loadedUiBoxHost.TryGetEvilHopAsset<UIBoxDynamicAsset>(out var loadedUiBox));
                Assert.Equal(12.5f, loadedUiBox.Physical.BorderWidth);
                Assert.Equal(uiBoxBytes, loadedUiBoxHost.ToAssetRecord().Data);

                var loadedFlameHost = iniArchive.GetHost(flameId);
                Assert.True(loadedFlameHost.TryGetEvilHopAsset<FlameEmitterDynamicAsset>(out var loadedFlame));
                AssertVector3Close(10f, 20f, 30f, loadedFlame.Physical.Location);
                Assert.Equal(flameBytes, loadedFlameHost.ToAssetRecord().Data);

                string savedHipPath = Path.Combine(directory, "INCREDIBLES_PROTO_SAVED.HIP");
                iniArchive.Save(savedHipPath);

                // Binary sniffer does not infer Incredibles prototype_2004-07-19 UI/FlameEmitter flags,
                // so verify the saved binary archive preserves exact prototype payload bytes and reopens cleanly with protoProfile.
                var reloadedContainer = ArchiveContainerAdapter.Default.Load(savedHipPath, knownGame: GameVersion.Incredibles);
                Assert.Equal(uiBoxBytes, Assert.Single(reloadedContainer.Assets, a => a.AssetID == uiBoxId).Data);
                Assert.Equal(flameBytes, Assert.Single(reloadedContainer.Assets, a => a.AssetID == flameId).Data);

                reloadedContainer.FormatProfile = protoProfile;
                var reopened = new Archive(reloadedContainer, savedHipPath, subscriptions: false, out List<AssetError> reopenErrors);
                try
                {
                    Assert.Empty(reopenErrors);
                    Assert.Equal(protoProfile, reopened.FormatProfile);
                    Assert.True(reopened.GetHost(uiBoxId).TryGetEvilHopAsset<UIBoxDynamicAsset>(out var reopenedUiBox));
                    Assert.Equal(12.5f, reopenedUiBox.Physical.BorderWidth);
                    Assert.Equal(uiBoxBytes, reopened.GetHost(uiBoxId).ToAssetRecord().Data);
                    Assert.True(reopened.GetHost(flameId).TryGetEvilHopAsset<FlameEmitterDynamicAsset>(out var reopenedFlame));
                    AssertVector3Close(10f, 20f, 30f, reopenedFlame.Physical.Location);
                    Assert.Equal(flameBytes, reopened.GetHost(flameId).ToAssetRecord().Data);
                }
                finally
                {
                    reopened.Dispose();
                }
            }
            finally
            {
                iniArchive.Dispose();
            }
        }
        finally
        {
            sourceArchive.Dispose();
        }
    }
}
