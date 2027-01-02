using EvilHop.Assets;
using IndustrialPark.Archives;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using IndustrialPark.Assets;

namespace IndustrialPark.AssetEditors;

/// <summary>
/// Coordinates read-only validation, mutable list collection, multi-target commits,
/// and transactional commit rollback for <see cref="AssetPropertyCollectionEditor"/>.
/// </summary>
internal static class CollectionCommitCoordinator
{
    internal static bool TryCommitMultiTargetImmutableOrArray(
        ITypeDescriptorContext context,
        IReadOnlyList<object> rawTargets,
        AssetPropertyCollectionOptionsAttribute options,
        object candidateValue,
        out int updatedCount,
        out string errorMessage)
    {
        updatedCount = 0;
        errorMessage = null;

        bool isImmutableArray = CollectionTypeReflectionHelper.TryGetImmutableArrayElementType(candidateValue?.GetType(), out Type immutableElementType);
        Func<object, int> lengthGetter = isImmutableArray
            ? CollectionTypeReflectionHelper.GetImmutableArrayLengthGetter(immutableElementType)
            : null;
        int candidateImmutableLength = isImmutableArray ? lengthGetter(candidateValue) : -1;
        Array candidateArray = candidateValue as Array;

        var writableTargets = new List<(PropertyDescriptor Descriptor, object Owner, object OriginalValue)>(rawTargets.Count);

        for (int i = 0; i < rawTargets.Count; i++)
        {
            if (!MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(
                    context?.PropertyDescriptor,
                    rawTargets[i],
                    out PropertyDescriptor targetProp,
                    out object owner))
            {
                continue;
            }

            object targetOriginal = targetProp.GetValue(owner);
            bool fixedLength = IsFixedLength(options, targetProp);

            if (isImmutableArray &&
                targetOriginal != null &&
                CollectionTypeReflectionHelper.TryGetImmutableArrayElementType(targetOriginal.GetType(), out Type targetElementType) &&
                targetElementType == immutableElementType)
            {
                int targetOriginalLength = lengthGetter(targetOriginal);
                if (targetOriginalLength >= 0 &&
                    targetOriginalLength != candidateImmutableLength &&
                    fixedLength)
                {
                    errorMessage = $"Collection length is fixed at {targetOriginalLength} elements (cannot change to {candidateImmutableLength}).";
                    return false;
                }
            }
            else if (candidateArray != null &&
                     targetOriginal is Array targetOriginalArray &&
                     targetOriginalArray.Length != candidateArray.Length &&
                     fixedLength)
            {
                errorMessage = $"Collection length is fixed at {targetOriginalArray.Length} elements (cannot change to {candidateArray.Length}).";
                return false;
            }

            if (!targetProp.IsReadOnly)
                writableTargets.Add((targetProp, owner, targetOriginal));
        }

        var appliedTargets = new List<(PropertyDescriptor Descriptor, object Owner, object OriginalValue)>(writableTargets.Count);
        for (int i = 0; i < writableTargets.Count; i++)
        {
            var (targetProp, owner, targetOriginal) = writableTargets[i];
            try
            {
                object perTargetValue = MultiTargetEditorHelper.CloneElement(candidateValue);
                targetProp.SetValue(owner, perTargetValue);
                appliedTargets.Add((targetProp, owner, targetOriginal));
            }
            catch (TargetInvocationException ex) when (ex.InnerException is ArgumentException argEx)
            {
                errorMessage = FormatCommitFailureWithRollback(argEx.Message, RollbackTargets(appliedTargets));
                return false;
            }
            catch (ArgumentException argEx)
            {
                errorMessage = FormatCommitFailureWithRollback(argEx.Message, RollbackTargets(appliedTargets));
                return false;
            }
        }

        updatedCount = appliedTargets.Count;
        return true;
    }

    internal static List<IList> CollectMutableTargetLists(ITypeDescriptorContext context, object value)
    {
        var result = new List<IList>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);

        IReadOnlyList<object> rawTargets = MultiTargetEditorHelper.GetRawTargets(context);
        for (int i = 0; i < rawTargets.Count; i++)
        {
            if (MultiTargetEditorHelper.TryGetTargetPropertyValue(context, rawTargets[i], out object targetValue) &&
                targetValue is IList targetList &&
                !targetList.IsReadOnly &&
                !targetList.IsFixedSize &&
                seen.Add(targetList))
            {
                result.Add(targetList);
            }
        }

        if (result.Count == 0 && value is IList valueList && !valueList.IsReadOnly && !valueList.IsFixedSize && seen.Add(valueList))
            result.Add(valueList);

        return result;
    }

    internal static bool TryValidateMutableCollectionCommit(
        ITypeDescriptorContext context,
        GameVersion game,
        Array candidateItems,
        out string errorMessage)
    {
        errorMessage = null;
        if (candidateItems == null || !AnimationAssetWriteValidator.IsRevisedGame(game))
            return true;

        string propertyName = context?.PropertyDescriptor?.Name;
        bool isTimes = string.Equals(propertyName, nameof(AnimationAsset.Times), StringComparison.Ordinal);
        bool isKeys = !isTimes && string.Equals(propertyName, nameof(AnimationAsset.Keys), StringComparison.Ordinal);
        bool isTranslations = !isTimes && !isKeys && string.Equals(propertyName, nameof(AnimationAsset.Translations), StringComparison.Ordinal);
        if (!isTimes && !isKeys && !isTranslations)
            return true;

        IReadOnlyList<object> unwrappedTargets = MultiTargetEditorHelper.UnwrapTargets(context);
        if (unwrappedTargets.Count == 0)
            return true;

        IReadOnlyList<float> candidateTimes = null;
        IReadOnlyList<AnimationAsset.Key> candidateKeys = null;
        IReadOnlyList<AnimationAsset.FixedVector3> candidateTranslations = null;
        if (isTimes)
        {
            candidateTimes = ToTypedList<float>(candidateItems);
            if (candidateTimes == null)
                return true;
        }
        else if (isKeys)
        {
            candidateKeys = ToTypedList<AnimationAsset.Key>(candidateItems);
            if (candidateKeys == null)
                return true;
        }
        else
        {
            candidateTranslations = ToTypedList<AnimationAsset.FixedVector3>(candidateItems);
            if (candidateTranslations == null)
                return true;
        }

        for (int i = 0; i < unwrappedTargets.Count; i++)
        {
            AnimationAsset animTarget = unwrappedTargets[i] switch
            {
                AnimationAsset direct => direct,
                AssetHost { EvilHopAsset: AnimationAsset hosted } => hosted,
                _ => null
            };

            if (animTarget == null)
                continue;

            bool valid = isTimes
                ? AnimationAssetWriteValidator.TryValidateCandidateTimes(animTarget, game, candidateTimes, out errorMessage)
                : isKeys
                    ? AnimationAssetWriteValidator.TryValidateCandidateKeys(animTarget, game, candidateKeys, out errorMessage)
                    : AnimationAssetWriteValidator.TryValidateCandidateTranslations(animTarget, game, candidateTranslations, out errorMessage);

            if (!valid)
                return false;
        }

        return true;
    }

    private static IReadOnlyList<T> ToTypedList<T>(Array array)
    {
        if (array is IReadOnlyList<T> typed)
            return typed;

        var list = new List<T>(array.Length);
        for (int i = 0; i < array.Length; i++)
        {
            if (array.GetValue(i) is T item)
                list.Add(item);
            else
                return null;
        }

        return list;
    }

    /// <summary>
    /// Validates <see cref="System.Collections.Immutable.ImmutableArray{T}"/> length constraints
    /// read-only against <see cref="AssetPropertyCollectionOptionsAttribute"/> metadata across all
    /// resolved targets without invoking <see cref="PropertyDescriptor.SetValue"/>.
    /// </summary>
    internal static bool TryValidateImmutableArrayCommit(
        ITypeDescriptorContext context,
        AssetPropertyCollectionOptionsAttribute options,
        object originalValue,
        object candidateValue,
        out string errorMessage)
    {
        errorMessage = null;
        if (candidateValue == null || ReferenceEquals(originalValue, candidateValue))
            return true;

        if (!CollectionTypeReflectionHelper.TryGetImmutableArrayElementType(candidateValue.GetType(), out Type elementType))
            return true;

        if (originalValue != null &&
            (!CollectionTypeReflectionHelper.TryGetImmutableArrayElementType(originalValue.GetType(), out Type originalElementType) ||
             originalElementType != elementType))
        {
            return true;
        }

        Func<object, int> lengthGetter = CollectionTypeReflectionHelper.GetImmutableArrayLengthGetter(elementType);
        int candidateLength = lengthGetter(candidateValue);
        IReadOnlyList<object> rawTargets = MultiTargetEditorHelper.GetRawTargets(context);

        if (rawTargets.Count == 0)
        {
            if (originalValue != null && IsFixedLength(options, context?.PropertyDescriptor))
            {
                int originalLength = lengthGetter(originalValue);
                if (originalLength >= 0 && originalLength != candidateLength)
                {
                    errorMessage = $"Collection length is fixed at {originalLength} elements (cannot change to {candidateLength}).";
                    return false;
                }
            }
            return true;
        }

        for (int i = 0; i < rawTargets.Count; i++)
        {
            if (!MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(
                    context?.PropertyDescriptor,
                    rawTargets[i],
                    out PropertyDescriptor targetProp,
                    out object owner))
            {
                continue;
            }

            if (!IsFixedLength(options, targetProp))
                continue;

            object targetOriginal = targetProp.GetValue(owner);
            if (targetOriginal != null &&
                CollectionTypeReflectionHelper.TryGetImmutableArrayElementType(targetOriginal.GetType(), out Type targetElementType) &&
                targetElementType == elementType)
            {
                int targetOriginalLength = lengthGetter(targetOriginal);
                if (targetOriginalLength >= 0 && targetOriginalLength != candidateLength)
                {
                    errorMessage = $"Collection length is fixed at {targetOriginalLength} elements (cannot change to {candidateLength}).";
                    return false;
                }
            }
        }

        return true;
    }

    internal static IReadOnlyList<Exception> RollbackTargets(
        List<(PropertyDescriptor Descriptor, object Owner, object OriginalValue)> appliedTargets)
    {
        List<Exception> rollbackErrors = null;
        for (int i = appliedTargets.Count - 1; i >= 0; i--)
        {
            var (descriptor, owner, originalValue) = appliedTargets[i];
            try
            {
                descriptor.SetValue(owner, originalValue);
            }
            catch (Exception ex)
            {
                Exception unwrapped = ex is TargetInvocationException tie && tie.InnerException != null
                    ? tie.InnerException
                    : ex;
                Trace.TraceWarning(
                    $"Failed to roll back property '{descriptor?.Name}' on target '{owner?.GetType().Name}': {unwrapped.Message}");
                rollbackErrors ??= new List<Exception>();
                rollbackErrors.Add(unwrapped);
            }
        }

        return rollbackErrors ?? (IReadOnlyList<Exception>)Array.Empty<Exception>();
    }

    private static bool IsFixedLength(AssetPropertyCollectionOptionsAttribute options, PropertyDescriptor targetProp)
    {
        if (options is { AllowAdd: false, AllowRemove: false })
            return true;

        if (targetProp?.Attributes[typeof(AssetPropertyCollectionOptionsAttribute)] is AssetPropertyCollectionOptionsAttribute targetOptions)
            return targetOptions is { AllowAdd: false, AllowRemove: false };

        return false;
    }

    private static string FormatCommitFailureWithRollback(string commitError, IReadOnlyList<Exception> rollbackErrors)
    {
        if (rollbackErrors.Count == 0)
            return commitError;

        return $"{commitError} (rollback failed for {rollbackErrors.Count} target(s): {rollbackErrors[0].Message})";
    }
}
