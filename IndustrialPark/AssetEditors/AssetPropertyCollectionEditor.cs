using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark.ArchiveEditors;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Linq;
using IndustrialPark.Other;
using IndustrialPark.Assets;
using IndustrialPark.ArchiveEditors.Dialogs;

namespace IndustrialPark.AssetEditors;

public interface ICollectionEditorService
{
    Array EditCollection(GameVersion game, Type elementType, Array items, AssetPropertyCollectionOptionsAttribute options);
}

[AttributeUsage(AttributeTargets.Property)]
public class AssetPropertyCollectionOptionsAttribute : Attribute
{
    public bool AllowAdd { get; set; }
    public bool AllowRemove { get; set; }
    public bool AllowReorder { get; set; }
    public bool AllowCopy { get; set; }
    public bool AllowSearch { get; set; }

    public AssetPropertyCollectionOptionsAttribute(bool allowAdd = true, bool allowRemove = true, bool allowCopy = true, bool allowReorder = true, bool allowSearch = false)
    {
        AllowAdd = allowAdd;
        AllowRemove = allowRemove;
        AllowReorder = allowReorder;
        AllowCopy = allowCopy;
        AllowSearch = allowSearch;
    }
}

public class AssetPropertyCollectionEditor : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext context) =>
        UITypeEditorEditStyle.Modal;

    public override object EditValue(ITypeDescriptorContext context, IServiceProvider provider, object value)
    {
        AssetPropertyCollectionOptionsAttribute options =
            context?.PropertyDescriptor?.Attributes[typeof(AssetPropertyCollectionOptionsAttribute)] as AssetPropertyCollectionOptionsAttribute;

        var editorService = provider?.GetService(typeof(ICollectionEditorService)) as ICollectionEditorService;
        Platform? platform = CollectionEditorContextResolver.ResolvePlatform(context?.Instance, provider);
        FormatProfile formatProfile = CollectionEditorContextResolver.ResolveFormatProfile(context?.Instance, context?.PropertyDescriptor);
        var owner = provider?.GetService(typeof(System.Windows.Forms.IWin32Window)) as System.Windows.Forms.IWin32Window
            ?? provider as System.Windows.Forms.IWin32Window;
        Func<GameVersion, Type, Array, AssetPropertyCollectionOptionsAttribute, Array> openEditor =
            editorService != null
                ? editorService.EditCollection
                : (g, t, items, opts) => CollectionEditor.Get(g, platform, t, items, opts, owner, formatProfile);

        List<Physical.IParticleSystemAsset> particleTargets = MultiTargetEditorHelper.UnwrapTargets(context?.Instance)
            .OfType<Physical.IParticleSystemAsset>()
            .ToList();
        if (particleTargets.Count > 0 &&
            string.Equals(context?.PropertyDescriptor?.Name, nameof(Physical.IParticleSystemAsset.CommandData), StringComparison.Ordinal))
        {
            return EvilHopParticleCommandAdapter.EditParticleSystemCommands(
                particleTargets,
                context?.Instance,
                provider,
                options,
                value,
                openEditor);
        }

        object seedValue = value;
        if (seedValue == null && MultiTargetEditorHelper.TryGetFirstTargetPropertyValue(context, out object firstTargetValue))
            seedValue = firstTargetValue;

        Type propertyType = context?.PropertyDescriptor?.PropertyType;
        if (!CollectionTypeReflectionHelper.TryResolveCollectionElementType(seedValue, propertyType, out Type originalElementType))
            return value;

        GameVersion game = CollectionEditorContextResolver.ResolveGameVersion(context?.Instance, provider);
        Array sourceArray = CollectionTypeReflectionHelper.CopyToTypedArray(seedValue, originalElementType);
        Array editableArray = CollectionElementWrapperAdapter.WrapForEditing(sourceArray);
        if (ReferenceEquals(editableArray, sourceArray))
            CollectionElementWrapperAdapter.CloneElementsInPlace(editableArray);

        Array result = openEditor(game, editableArray.GetType().GetElementType(), editableArray, options);
        if (result == null)
            return value;

        Type effectiveTargetType = propertyType ?? seedValue?.GetType();
        bool isImmutableOrArray =
            CollectionTypeReflectionHelper.TryGetImmutableArrayElementType(effectiveTargetType, out _) ||
            (effectiveTargetType?.IsArray == true);

        if (!isImmutableOrArray)
        {
            List<IList> targetLists = CollectionCommitCoordinator.CollectMutableTargetLists(context, value);
            if (targetLists.Count > 0)
            {
                Array unwrapped = CollectionElementWrapperAdapter.UnwrapEditedArray(result, originalElementType);
                if (!CollectionCommitCoordinator.TryValidateMutableCollectionCommit(context, game, unwrapped, out string mutableValidationError))
                {
                    CollectionEditorErrorReporter.Report(provider, editorService, mutableValidationError);
                    return value;
                }

                bool clonePerTarget = targetLists.Count > 1;
                for (int i = 0; i < targetLists.Count; i++)
                {
                    IList targetList = targetLists[i];
                    targetList.Clear();
                    foreach (object item in unwrapped)
                        targetList.Add(clonePerTarget ? MultiTargetEditorHelper.CloneElement(item) : item);
                }

                if (provider?.GetService(typeof(IAssetPropertyChangeNotifier)) is IAssetPropertyChangeNotifier inPlaceNotifier)
                    inPlaceNotifier.NotifyPropertyChanged();

                if (targetLists.Count > 1 && context?.PropertyDescriptor is { IsReadOnly: false })
                    return value;

                return value ?? targetLists[0];
            }
        }

        object applied = CollectionElementWrapperAdapter.ApplyEditedResult(result, originalElementType, value, propertyType, out bool mutatedInPlace);
        IReadOnlyList<object> rawTargets = MultiTargetEditorHelper.GetRawTargets(context);
        if (isImmutableOrArray && rawTargets.Count > 1)
        {
            if (!CollectionCommitCoordinator.TryCommitMultiTargetImmutableOrArray(context, rawTargets, options, applied, out int updatedCount, out string multiValidationError))
            {
                CollectionEditorErrorReporter.Report(provider, editorService, multiValidationError);
                return value;
            }

            if (updatedCount > 0 && provider?.GetService(typeof(IAssetPropertyChangeNotifier)) is IAssetPropertyChangeNotifier multiNotifier)
                multiNotifier.NotifyPropertyChanged();

            return value;
        }

        if (!CollectionCommitCoordinator.TryValidateImmutableArrayCommit(context, options, value, applied, out string validationError))
        {
            CollectionEditorErrorReporter.Report(provider, editorService, validationError);
            return value;
        }

        if (mutatedInPlace && provider?.GetService(typeof(IAssetPropertyChangeNotifier)) is IAssetPropertyChangeNotifier notifier)
            notifier.NotifyPropertyChanged();

        return applied;
    }

    // Backward-compatible internal forwarding facades for existing tests
    internal static GameVersion ResolveGameVersion(object instance, IServiceProvider provider = null) =>
        CollectionEditorContextResolver.ResolveGameVersion(instance, provider);

    internal static Endianness ResolveEndianness(object instance, IServiceProvider provider = null) =>
        CollectionEditorContextResolver.ResolveEndianness(instance, provider);

    internal static Platform? ResolvePlatform(object instance, IServiceProvider provider = null) =>
        CollectionEditorContextResolver.ResolvePlatform(instance, provider);

    internal static bool TryGetImmutableArrayElementType(Type type, out Type elementType) =>
        CollectionTypeReflectionHelper.TryGetImmutableArrayElementType(type, out elementType);

    internal static bool TryResolveCollectionElementType(object value, out Type elementType) =>
        CollectionTypeReflectionHelper.TryResolveCollectionElementType(value, out elementType);

    internal static bool TryResolveCollectionElementType(object value, Type propertyType, out Type elementType) =>
        CollectionTypeReflectionHelper.TryResolveCollectionElementType(value, propertyType, out elementType);

    internal static Array CopyToTypedArray(object value, Type elementType) =>
        CollectionTypeReflectionHelper.CopyToTypedArray(value, elementType);

    internal static bool IsPrimitiveWrappedType(Type type) =>
        CollectionElementWrapperAdapter.IsPrimitiveWrappedType(type);

    internal static Array WrapForEditing(Array array) =>
        CollectionElementWrapperAdapter.WrapForEditing(array);

    internal static object UnwrapEditedResult(Array result, Type originalElementType, object originalValue) =>
        ApplyEditedResult(result, originalElementType, originalValue);

    internal static object ApplyEditedResult(Array result, Type originalElementType, object originalValue) =>
        ApplyEditedResult(result, originalElementType, originalValue, out _);

    internal static object ApplyEditedResult(Array result, Type originalElementType, object originalValue, out bool mutatedInPlace) =>
        ApplyEditedResult(result, originalElementType, originalValue, null, out mutatedInPlace);

    internal static object ApplyEditedResult(Array result, Type originalElementType, object originalValue, Type targetPropertyType, out bool mutatedInPlace) =>
        CollectionElementWrapperAdapter.ApplyEditedResult(result, originalElementType, originalValue, targetPropertyType, out mutatedInPlace);

    internal static bool TryValidateImmutableArrayCommit(
        ITypeDescriptorContext context,
        AssetPropertyCollectionOptionsAttribute options,
        object originalValue,
        object candidateValue,
        out string errorMessage) =>
        CollectionCommitCoordinator.TryValidateImmutableArrayCommit(context, options, originalValue, candidateValue, out errorMessage);
}
