using System;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using IndustrialPark.AssetEditors;

namespace IndustrialPark.Randomizer;

public partial class RandomizerSettings
{
    private static bool IsComputedWarpProperty(PropertyInfo property) =>
        property.Name is nameof(IncludeMastermind1Warp) or nameof(IncludeMastermind2Warp);

    public RandomizerSettings()
    {
        TikiProbabilities = new TikiProbabilities();
        EnemyProbabilities = new EnemyProbabilities();
        EnemyProbabilitiesMovie = new EnemyProbabilitiesMovie();

        PowerupCheatsBFBB = new PowerupCheatsBFBB();
        PowerupCheatsScooby = new PowerupCheatsScooby();
        PowerupCheatsMovie = new PowerupCheatsMovie();

        Power_Up_Pool_Scooby = new PowerupPoolScooby();
    }

    public void SetAllFalse()
    {
        PowerupCheatsMovie.Preset = Preset.Nothing;
        bootLevelMode = BootLevelMode.Default;

        foreach (PropertyInfo property in GetType().GetProperties())
        {
            if (IsComputedWarpProperty(property))
                continue;

            if (property.PropertyType == typeof(bool) && property.CanWrite)
                property.SetValue(this, false);
        }
    }

    public void ResetToDefault(int game)
    {
        foreach (PropertyInfo property in GetType().GetProperties())
        {
            if (!property.CanRead || !property.CanWrite || IsComputedWarpProperty(property))
                continue;

            var attributes = property.GetCustomAttributes<GameAttribute>(true).ToArray();

            var attribute =
                attributes.FirstOrDefault(a => a.Game == game) ??
                attributes.FirstOrDefault(a => a.Game == -1);

            if (attribute != null)
            {
                if (attribute.Value != null && property.PropertyType.IsInstanceOfType(attribute.Value))
                    property.SetValue(this, attribute.Value);
            }
            else if (property.PropertyType == typeof(bool))
            {
                property.SetValue(this, false);
            }
        }
    }

    public void SetDynamicProperties(DynamicTypeDescriptor dt, int game)
    {
        foreach (PropertyDescriptor property in TypeDescriptor.GetProperties(this))
        {
            var attributes = GetType()
                .GetProperty(property.Name)?
                .GetCustomAttributes<GameAttribute>(true)
                .ToArray() ?? Array.Empty<GameAttribute>();

            if (!attributes.Any(a => a.Game == -1 || a.Game == game))
                dt.RemoveProperty(property.Name);
        }
    }
}
