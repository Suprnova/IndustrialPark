using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Threading;

namespace IndustrialPark.AssetEditors;

/// <summary>
/// <see cref="EnumConverter"/> for <see cref="ParticleSystemAsset.Behavior"/> that enforces
/// the 8-bit flag limit (<c>&lt;= 0xFF</c>) in PropertyGrid when editing <see cref="GameVersion.N100F"/>
/// or <see cref="GameVersion.BFBB"/> assets, including mixed-game multi-selections.
/// </summary>
public sealed class ParticleSystemBehaviorFlagsConverter : EnumConverter
{
    private static StandardValuesCollection singleByteStandardValues;

    public ParticleSystemBehaviorFlagsConverter()
        : base(typeof(ParticleSystemAsset.Behavior))
    {
    }

    public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext context)
    {
        StandardValuesCollection baseValues = base.GetStandardValues(context);
        if (baseValues == null || !TryResolveSingleByteGame(context, out _))
            return baseValues;

        StandardValuesCollection cached = Volatile.Read(ref singleByteStandardValues);
        if (cached != null)
            return cached;

        var filtered = new List<object>(baseValues.Count);
        foreach (object item in baseValues)
        {
            if (item is ParticleSystemAsset.Behavior behavior
                && (uint)behavior <= ParticleSystemAssetWriteValidator.MaxSingleByteFlags)
            {
                filtered.Add(item);
            }
        }

        var created = new StandardValuesCollection(filtered);
        Volatile.Write(ref singleByteStandardValues, created);
        return created;
    }

    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
    {
        object converted = base.ConvertFrom(context, culture, value);
        if (converted is ParticleSystemAsset.Behavior behavior
            && TryResolveSingleByteGame(context, out GameVersion singleByteGame)
            && !ParticleSystemAssetWriteValidator.TryValidateFlags(behavior, singleByteGame, out string errorMessage))
        {
            throw new ArgumentException(errorMessage, nameof(value));
        }

        return converted;
    }

    private static bool TryResolveSingleByteGame(ITypeDescriptorContext context, out GameVersion singleByteGame)
    {
        singleByteGame = default;
        if (context == null)
            return false;

        object instance = context.Instance;
        if (instance is object[] array)
        {
            bool anyResolvedFromElement = false;
            for (int i = 0; i < array.Length; i++)
            {
                if (TryResolveGameFromItem(array[i], out GameVersion itemGame))
                {
                    anyResolvedFromElement = true;
                    if (ParticleSystemAssetWriteValidator.UsesSingleByteFlags(itemGame))
                    {
                        singleByteGame = itemGame;
                        return true;
                    }
                }
            }

            if (anyResolvedFromElement)
                return false;
        }
        else if (TryResolveGameFromItem(instance, out GameVersion itemGame))
        {
            if (ParticleSystemAssetWriteValidator.UsesSingleByteFlags(itemGame))
            {
                singleByteGame = itemGame;
                return true;
            }

            return false;
        }

        if (HasFallbackGameSource(instance, context))
        {
            GameVersion fallbackGame = CollectionEditorContextResolver.ResolveGameVersion(instance, context);
            if (ParticleSystemAssetWriteValidator.UsesSingleByteFlags(fallbackGame))
            {
                singleByteGame = fallbackGame;
                return true;
            }
        }

        return false;
    }

    private static bool TryResolveGameFromItem(object item, out GameVersion game)
    {
        if (item is DynamicTypeDescriptor dtd && dtd.FormatProfile != null)
        {
            game = dtd.FormatProfile.Game;
            return true;
        }

        object target = MultiTargetEditorHelper.UnwrapSingle(item);
        if (target is AssetHost host)
        {
            game = host.Game;
            return true;
        }

        if (target is GenericAssetDataContainer container)
        {
            game = container.game;
            return true;
        }

        if (target is ILinkContextProvider instanceContextProvider)
        {
            game = instanceContextProvider.GetLinkEditContext(null).Game;
            return true;
        }

        game = default;
        return false;
    }

    private static bool HasFallbackGameSource(object instance, IServiceProvider provider)
    {
        object target = MultiTargetEditorHelper.UnwrapTarget(instance);
        if (target is AssetHost or GenericAssetDataContainer or ILinkContextProvider)
            return true;

        return provider?.GetService(typeof(ILinkContextProvider)) is ILinkContextProvider;
    }
}
