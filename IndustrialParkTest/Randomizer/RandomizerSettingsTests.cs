using IndustrialPark.Randomizer;
using Newtonsoft.Json;
using System;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using Xunit;
using RandomizerEngine = IndustrialPark.Randomizer.Randomizer;

namespace IndustrialParkTest.Randomizer;

public sealed class RandomizerSettingsTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_rand_settings_tests_{Guid.NewGuid():N}");

    public RandomizerSettingsTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, recursive: true);
    }

    #region Deterministic Hashing

    [Fact]
    public void ComputeDeterministicHash_MatchesPinnedValuesForDefaultGameSettings()
    {
        var raw = new RandomizerSettings();
        var bfbb = new RandomizerEngine(0).settings;
        var scooby = new RandomizerEngine(1).settings;
        var movie = new RandomizerEngine(2).settings;

        uint rawHash = raw.ComputeDeterministicHash();
        uint bfbbHash = bfbb.ComputeDeterministicHash();
        uint scoobyHash = scooby.ComputeDeterministicHash();
        uint movieHash = movie.ComputeDeterministicHash();

        Assert.Equal(3593687u, rawHash);
        Assert.Equal(2962823916u, bfbbHash);
        Assert.Equal(1870722533u, scoobyHash);
        Assert.Equal(3087778337u, movieHash);

        Assert.Equal(unchecked((int)rawHash), raw.GetHashCode());
        Assert.Equal(unchecked((int)bfbbHash), bfbb.GetHashCode());
        Assert.Equal(unchecked((int)scoobyHash), scooby.GetHashCode());
        Assert.Equal(unchecked((int)movieHash), movie.GetHashCode());

        // Distinct game defaults produce distinct hashes.
        Assert.NotEqual(bfbbHash, scoobyHash);
        Assert.NotEqual(bfbbHash, movieHash);
        Assert.NotEqual(scoobyHash, movieHash);

        // Fresh instances with identical defaults produce identical hashes and are equal.
        var bfbbCopy = new RandomizerEngine(0).settings;
        Assert.Equal(bfbb, bfbbCopy);
        Assert.Equal(bfbbHash, bfbbCopy.ComputeDeterministicHash());
        Assert.Equal(bfbb.GetHashCode(), bfbbCopy.GetHashCode());
    }

    [Fact]
    public void ComputeDeterministicHash_NormalizesNegativeZeroFloats()
    {
        var positiveZero = new RandomizerEngine(0).settings;
        var negativeZero = new RandomizerEngine(0).settings;

        positiveZero.boulderMin = 0.0f;
        positiveZero.surfMin = 0.0f;
        positiveZero.lodtValue = 0.0f;

        negativeZero.boulderMin = -0.0f;
        negativeZero.surfMin = -0.0f;
        negativeZero.lodtValue = -0.0f;

        Assert.True(positiveZero.Equals(negativeZero));
        Assert.True(negativeZero.Equals(positiveZero));
        Assert.Equal(positiveZero.ComputeDeterministicHash(), negativeZero.ComputeDeterministicHash());
        Assert.Equal(positiveZero.GetHashCode(), negativeZero.GetHashCode());
    }

    [Fact]
    public void ComputeDeterministicHash_DistinguishesStringArrayBoundariesAndNullVsEmpty()
    {
        var a = new RandomizerSettings { skipFiles = ["ab", "c"] };
        var b = new RandomizerSettings { skipFiles = ["a", "bc"] };

        Assert.False(a.Equals(b));
        Assert.NotEqual(a.ComputeDeterministicHash(), b.ComputeDeterministicHash());

        var nullArray = new RandomizerSettings { skipFiles = null };
        var emptyArray = new RandomizerSettings { skipFiles = Array.Empty<string>() };
        var nullArray2 = new RandomizerSettings { skipFiles = null };
        var emptyArray2 = new RandomizerSettings { skipFiles = Array.Empty<string>() };

        Assert.True(nullArray.Equals(nullArray2));
        Assert.Equal(nullArray.ComputeDeterministicHash(), nullArray2.ComputeDeterministicHash());

        Assert.True(emptyArray.Equals(emptyArray2));
        Assert.Equal(emptyArray.ComputeDeterministicHash(), emptyArray2.ComputeDeterministicHash());

        Assert.False(nullArray.Equals(emptyArray));
        Assert.NotEqual(nullArray.ComputeDeterministicHash(), emptyArray.ComputeDeterministicHash());
    }

    #endregion

    #region BootLevel Null and Length Guard

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("H")]
    [InlineData("HB0")]
    [InlineData("HB012")]
    public void BootLevel_SetterRejectsNullAndInvalidLengthWithArgumentException(string invalidBootLevel)
    {
        var settings = new RandomizerSettings { BootLevel = "HB01" };

        Assert.Throws<ArgumentException>(() => { settings.BootLevel = invalidBootLevel; });
        Assert.Equal("HB01", settings.BootLevel);
    }

    [Fact]
    public void LoadPreset_WithNullBootLevelJson_FailsCleanlyWithoutNullReferenceException()
    {
        string path = Path.Combine(tempRoot, "null_boot_level.json");
        File.WriteAllText(path, JsonConvert.SerializeObject(new
        {
            version = RandomizerEngine.currVersion,
            game = 0,
            seedText = "abc",
            seed = 123u,
            settings = new { BootLevel = (string)null }
        }));

        RandomizerPresetLoadResult result = RandomizerSettingsStore.LoadPreset(path);

        Assert.False(result.Succeeded);
        Assert.Equal(RandomizerPresetLoadStatus.Failed, result.Status);
        Assert.Null(result.Preset);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    #endregion

    #region Structural Equality and Completeness

    [Fact]
    public void RandomizerSettings_Equals_ComparesArraysByValueAndHandlesNullElements()
    {
        var a = new RandomizerEngine(0).settings;
        var b = new RandomizerEngine(0).settings;

        a.skipFiles = ["hb10", "db05", "b301"];
        b.skipFiles = ["hb10", "db05", "b301"];
        a.skipFilesWarps = ["hb00", null, "pg"];
        b.skipFilesWarps = ["hb00", null, "pg"];

        Assert.NotSame(a.skipFiles, b.skipFiles);
        Assert.NotSame(a.skipFilesWarps, b.skipFilesWarps);
        Assert.True(a.Equals(b));
        Assert.True(a.Equals((object)b));
        Assert.Equal(a.ComputeDeterministicHash(), b.ComputeDeterministicHash());
        Assert.Equal(a.GetHashCode(), b.GetHashCode());

        // Different order breaks equality.
        b.skipFiles = ["db05", "hb10", "b301"];
        Assert.False(a.Equals(b));
        Assert.NotEqual(a.ComputeDeterministicHash(), b.ComputeDeterministicHash());

        // Null vs non-null array on skipFilesWarps.
        b.skipFiles = ["hb10", "db05", "b301"];
        b.skipFilesWarps = null;
        Assert.False(a.Equals(b));
        Assert.NotEqual(a.ComputeDeterministicHash(), b.ComputeDeterministicHash());

        Assert.False(a.Equals((RandomizerSettings)null));
        Assert.False(a.Equals((object)null));
        Assert.False(a.Equals("not-settings"));
        Assert.True(a.Equals(a));
    }

    [Fact]
    public void RandomizerSettings_EqualsAndHash_IncludeFoodAndPowerUpPoolScooby()
    {
        var a = new RandomizerEngine(1).settings;
        var b = new RandomizerEngine(1).settings;

        Assert.True(a.Equals(b));
        Assert.Equal(a.ComputeDeterministicHash(), b.ComputeDeterministicHash());

        b.Food = !a.Food;
        Assert.False(a.Equals(b));
        Assert.NotEqual(a.ComputeDeterministicHash(), b.ComputeDeterministicHash());
        Assert.NotEqual(a.GetHashCode(), b.GetHashCode());

        b.Food = a.Food;
        b.Power_Up_Pool_Scooby.Monster_Token = 42;
        Assert.False(a.Equals(b));
        Assert.NotEqual(a.ComputeDeterministicHash(), b.ComputeDeterministicHash());
        Assert.NotEqual(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void RandomizerSettings_HandlesNullNestedHelpersSafely()
    {
        var a = new RandomizerSettings
        {
            TikiProbabilities = null,
            EnemyProbabilities = null,
            EnemyProbabilitiesMovie = null,
            PowerupCheatsBFBB = null,
            PowerupCheatsScooby = null,
            PowerupCheatsMovie = null,
            Power_Up_Pool_Scooby = null
        };
        var b = new RandomizerSettings
        {
            TikiProbabilities = null,
            EnemyProbabilities = null,
            EnemyProbabilitiesMovie = null,
            PowerupCheatsBFBB = null,
            PowerupCheatsScooby = null,
            PowerupCheatsMovie = null,
            Power_Up_Pool_Scooby = null
        };
        var nonNull = new RandomizerSettings();

        Assert.True(a.Equals(b));
        Assert.Equal(a.ComputeDeterministicHash(), b.ComputeDeterministicHash());
        Assert.Equal(a.GetHashCode(), b.GetHashCode());

        Assert.False(a.Equals(nonNull));
        Assert.False(nonNull.Equals(a));
        Assert.NotEqual(a.ComputeDeterministicHash(), nonNull.ComputeDeterministicHash());
    }

    [Fact]
    public void RandomizerSettings_EveryPersistedPropertyAffectsEqualsAndDeterministicHash()
    {
        foreach (PropertyInfo prop in typeof(RandomizerSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || !prop.CanWrite)
                continue;

            // Computed properties backed by skipFilesWarps.
            if (prop.Name is nameof(RandomizerSettings.IncludeMastermind1Warp) or nameof(RandomizerSettings.IncludeMastermind2Warp))
                continue;

            var baseline = new RandomizerEngine(0).settings;
            var mutated = new RandomizerEngine(0).settings;

            Assert.True(baseline.Equals(mutated), $"Baseline should equal copy before mutating {prop.Name}");

            MutateProperty(mutated, prop);

            Assert.False(baseline.Equals(mutated), $"Mutating {prop.Name} did not change Equals()");
            Assert.NotEqual(
                baseline.ComputeDeterministicHash(),
                mutated.ComputeDeterministicHash());
        }
    }

    private static void MutateProperty(object target, PropertyInfo prop)
    {
        Type t = prop.PropertyType;
        object current = prop.GetValue(target);

        if (t == typeof(bool))
            prop.SetValue(target, !(bool)current);
        else if (t == typeof(int))
            prop.SetValue(target, (int)current + 7);
        else if (t == typeof(float))
            prop.SetValue(target, (float)current + 3.25f);
        else if (t == typeof(string))
            prop.SetValue(target, (string)current == "HB01" ? "JF01" : "HB01");
        else if (t == typeof(string[]))
            prop.SetValue(target, new[] { "custom_skip" });
        else if (t == typeof(BootLevelMode))
            prop.SetValue(target, (BootLevelMode)current == BootLevelMode.Random ? BootLevelMode.Default : BootLevelMode.Random);
        else if (t == typeof(TikiProbabilities))
            ((TikiProbabilities)current).StoneTiki += 5;
        else if (t == typeof(EnemyProbabilities))
            ((EnemyProbabilities)current).BzztBot += 5;
        else if (t == typeof(EnemyProbabilitiesMovie))
            ((EnemyProbabilitiesMovie)current).Mervyn += 5;
        else if (t == typeof(PowerupCheatsBFBB))
            ((PowerupCheatsBFBB)current).CruiseBubble = !((PowerupCheatsBFBB)current).CruiseBubble;
        else if (t == typeof(PowerupCheatsScooby))
            ((PowerupCheatsScooby)current).Umbrella = !((PowerupCheatsScooby)current).Umbrella;
        else if (t == typeof(PowerupCheatsMovie))
            ((PowerupCheatsMovie)current).Pat_Throw = PowerupStatus.Upgraded;
        else if (t == typeof(PowerupPoolScooby))
            ((PowerupPoolScooby)current).Soap_Pack += 3;
        else
            throw new InvalidOperationException($"Unhandled property type {t.FullName} on {prop.Name}");
    }

    #endregion

    #region Seven Nested Helper Classes

    [Fact]
    public void TikiProbabilities_ValueEqualityAndDeterministicHash()
    {
        AssertHelperValueEqualityAndHash<TikiProbabilities>(() => new TikiProbabilities());
    }

    [Fact]
    public void EnemyProbabilities_ValueEqualityAndDeterministicHash()
    {
        AssertHelperValueEqualityAndHash<EnemyProbabilities>(() => new EnemyProbabilities());
    }

    [Fact]
    public void EnemyProbabilitiesMovie_ValueEqualityAndDeterministicHash()
    {
        AssertHelperValueEqualityAndHash<EnemyProbabilitiesMovie>(() => new EnemyProbabilitiesMovie());
    }

    [Fact]
    public void PowerupCheatsBFBB_ValueEqualityAndDeterministicHash()
    {
        AssertHelperValueEqualityAndHash<PowerupCheatsBFBB>(() => new PowerupCheatsBFBB());
    }

    [Fact]
    public void PowerupCheatsScooby_ValueEqualityAndDeterministicHash()
    {
        AssertHelperValueEqualityAndHash<PowerupCheatsScooby>(() => new PowerupCheatsScooby());
    }

    [Fact]
    public void PowerupPoolScooby_ValueEqualityAndDeterministicHash()
    {
        AssertHelperValueEqualityAndHash<PowerupPoolScooby>(() =>
        {
            var pool = new PowerupPoolScooby();
            pool.Reset();
            return pool;
        });
    }

    [Fact]
    public void PowerupCheatsMovie_ValueEqualityAndDeterministicHash_ComparesTenPropertiesAndIgnoresPreset()
    {
        AssertHelperValueEqualityAndHash<PowerupCheatsMovie>(
            () => new PowerupCheatsMovie(),
            skipPropertyName: nameof(PowerupCheatsMovie.Preset));

        // Verify _preset is ignored when all 10 individual powerup properties match.
        var fromBasicPreset = new PowerupCheatsMovie { Preset = Preset.Basic };
        var fromNothingThenEdited = new PowerupCheatsMovie
        {
            Preset = Preset.Nothing,
            SB_Health = HealthCount.Health_3,
            SB_KarateSpin = PowerupStatus.Given,
            SB_Bash = PowerupStatus.Given,
            SB_Bowl = PowerupStatus.Given,
            SB_Guitar = PowerupStatus.Given,
            Pat_Health = HealthCount.Health_3,
            Pat_StarSpin = PowerupStatus.Given,
            Pat_Cartwheel = PowerupStatus.Given,
            Pat_BellyFlop = PowerupStatus.Given,
            Pat_Throw = PowerupStatus.Given
        };

        Assert.NotEqual(fromBasicPreset.Preset, fromNothingThenEdited.Preset);
        Assert.True(fromBasicPreset.Equals(fromNothingThenEdited));
        Assert.True(fromNothingThenEdited.Equals(fromBasicPreset));
        Assert.True(fromBasicPreset.Equals((object)fromNothingThenEdited));
        Assert.Equal(fromBasicPreset.GetHashCode(), fromNothingThenEdited.GetHashCode());
    }

    private static void AssertHelperValueEqualityAndHash<T>(Func<T> factory, string skipPropertyName = null)
        where T : class, IEquatable<T>
    {
        T a = factory();
        T b = factory();

        Assert.NotSame(a, b);
        Assert.True(a.Equals(a));
        Assert.True(a.Equals(b));
        Assert.True(b.Equals(a));
        Assert.True(a.Equals((object)b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());

        Assert.False(a.Equals((T)null));
        Assert.False(a.Equals((object)null));
        Assert.False(a.Equals("wrong-type"));

        foreach (PropertyInfo prop in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || !prop.CanWrite || prop.Name == skipPropertyName)
                continue;

            T mutated = factory();
            object current = prop.GetValue(mutated);

            if (prop.PropertyType == typeof(int))
                prop.SetValue(mutated, (int)current + 13);
            else if (prop.PropertyType == typeof(bool))
                prop.SetValue(mutated, !(bool)current);
            else if (prop.PropertyType == typeof(HealthCount))
                prop.SetValue(mutated, (HealthCount)current == HealthCount.Health_6 ? HealthCount.Health_3 : HealthCount.Health_6);
            else if (prop.PropertyType == typeof(PowerupStatus))
                prop.SetValue(mutated, (PowerupStatus)current == PowerupStatus.Upgraded ? PowerupStatus.Inactive : PowerupStatus.Upgraded);
            else
                throw new InvalidOperationException($"Unhandled helper property type {prop.PropertyType.FullName} on {typeof(T).Name}.{prop.Name}");

            Assert.False(a.Equals(mutated), $"Mutating {typeof(T).Name}.{prop.Name} should break Equals");
            Assert.False(mutated.Equals(a), $"Mutating {typeof(T).Name}.{prop.Name} should break symmetric Equals");
            Assert.NotEqual(a.GetHashCode(), mutated.GetHashCode());
        }
    }

    #endregion

    #region Reset, SetAllFalse, and Property Metadata

    [Fact]
    public void SetAllFalse_PreservesSkipFilesWarpsAcrossGamesAndHandlesNullSkipFilesWarps()
    {
        var raw = new RandomizerSettings();
        Assert.Null(raw.skipFilesWarps);
        raw.SetAllFalse();
        Assert.Null(raw.skipFilesWarps);
        Assert.Equal(BootLevelMode.Default, raw.bootLevelMode);
        Assert.Equal(Preset.Nothing, raw.PowerupCheatsMovie.Preset);

        var bfbb = new RandomizerEngine(0).settings;
        bfbb.SetAllFalse();
        Assert.Equal(["hb00", "gy04", "b3", "pg"], bfbb.skipFilesWarps);
        Assert.DoesNotContain("s004", bfbb.skipFilesWarps);
        Assert.DoesNotContain("s005", bfbb.skipFilesWarps);
        Assert.False(bfbb.Pickups);
        Assert.False(bfbb.Warps);
        Assert.False(bfbb.bootHipLodtMulti);

        var scooby = new RandomizerEngine(1).settings;
        scooby.SetAllFalse();
        Assert.Equal(["s005", "s006"], scooby.skipFilesWarps);
        Assert.DoesNotContain("s004", scooby.skipFilesWarps);
        Assert.False(scooby.Pickups);
        Assert.False(scooby.Warps);
        Assert.False(scooby.Food);

        var movie = new RandomizerEngine(2).settings;
        movie.SetAllFalse();
        Assert.Empty(movie.skipFilesWarps);
        Assert.DoesNotContain("s004", movie.skipFilesWarps);
        Assert.DoesNotContain("s005", movie.skipFilesWarps);
        Assert.False(movie.Pickups);
        Assert.False(movie.FloatingBlockChallenge);
    }

    [Fact]
    public void ResetToDefault_RestoresCleanSkipFilesWarpsAcrossRepeatedGameSwitches()
    {
        var settings = new RandomizerSettings();

        int[] sequence = [1, 0, 2, 1, 0, 2, 0, 1];
        foreach (int game in sequence)
        {
            settings.ResetToDefault(game);

            switch (game)
            {
                case 0:
                    Assert.Equal(["hb00", "gy04", "b3", "pg"], settings.skipFilesWarps);
                    Assert.DoesNotContain("s004", settings.skipFilesWarps);
                    Assert.DoesNotContain("s005", settings.skipFilesWarps);
                    break;
                case 1:
                    Assert.Equal(["s005", "s006"], settings.skipFilesWarps);
                    Assert.True(settings.IncludeMastermind1Warp);
                    Assert.False(settings.IncludeMastermind2Warp);
                    // Mutate computed Scooby warp properties before switching to ensure subsequent resets stay clean.
                    settings.IncludeMastermind1Warp = false;
                    settings.IncludeMastermind2Warp = true;
                    break;
                case 2:
                    Assert.Empty(settings.skipFilesWarps);
                    Assert.DoesNotContain("s004", settings.skipFilesWarps);
                    Assert.DoesNotContain("s005", settings.skipFilesWarps);
                    break;
            }
        }
    }

    [Fact]
    public void LodtProperties_ExposeDistinctDisplayNameAndDescriptionMetadata()
    {
        PropertyInfo multiProp = typeof(RandomizerSettings).GetProperty(nameof(RandomizerSettings.bootHipLodtMulti));
        PropertyInfo valueProp = typeof(RandomizerSettings).GetProperty(nameof(RandomizerSettings.lodtValue));

        Assert.NotNull(multiProp);
        Assert.NotNull(valueProp);

        var multiDisplay = multiProp.GetCustomAttribute<DisplayNameAttribute>();
        var valueDisplay = valueProp.GetCustomAttribute<DisplayNameAttribute>();
        var multiDesc = multiProp.GetCustomAttribute<DescriptionAttribute>();
        var valueDesc = valueProp.GetCustomAttribute<DescriptionAttribute>();

        Assert.NotNull(multiDisplay);
        Assert.NotNull(valueDisplay);
        Assert.NotNull(multiDesc);
        Assert.NotNull(valueDesc);

        Assert.False(string.IsNullOrWhiteSpace(multiDisplay.DisplayName));
        Assert.False(string.IsNullOrWhiteSpace(valueDisplay.DisplayName));
        Assert.False(string.IsNullOrWhiteSpace(multiDesc.Description));
        Assert.False(string.IsNullOrWhiteSpace(valueDesc.Description));

        Assert.NotEqual(multiDisplay.DisplayName, valueDisplay.DisplayName);
        Assert.NotEqual(multiDesc.Description, valueDesc.Description);
    }

    #endregion
}
