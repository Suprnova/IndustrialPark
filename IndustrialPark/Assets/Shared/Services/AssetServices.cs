using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace IndustrialPark.Assets;

public interface IArchiveContext
{
    bool AssetExists(uint assetID);
    string GetAssetName(uint assetID);
    bool TryGetAsset(uint assetID, out Asset asset);
    bool TryGetAsset<T>(uint assetID, out T asset) where T : Asset;
    bool ContainsAssetInOpenArchives(uint assetID);
}

public interface IAssetVerificationService
{
    bool AssetExists(uint assetID);
    bool HasReferencesTo(uint assetID);
    void VerifyAssetReference(uint assetID, string propName, bool validReferenceRequired, List<string> result);
    void VerifyAsset(GenericAssetDataContainer container, List<string> result);
}

public interface IAssetEditorService
{
    void OpenAssetEditor(uint assetID);
}

public readonly record struct LinkEditContext(GameVersion Game, LinkType LinkType, uint OwnerAssetID);

public interface ILinkContextProvider
{
    LinkEditContext GetLinkEditContext(string propertyName);
}

public interface ILinkEditorService
{
    Link[] EditLinks(GameVersion game, Link[] currentLinks, LinkType linkType, uint ownerAssetID);
}

public interface IAssetRenderInvalidator
{
    void NotifyFogBackgroundColorChanged(AssetFOG fog);
    void SetupAsset(Asset asset);
    void RecalculateTransformation(Asset asset);
}

public sealed class HeadlessArchiveContext : IArchiveContext
{
    public static HeadlessArchiveContext Instance { get; } = new();

    public bool AssetExists(uint assetID) => false;

    public string GetAssetName(uint assetID) => $"0x{assetID:X8}";

    public bool TryGetAsset(uint assetID, out Asset asset)
    {
        asset = null;
        return false;
    }

    public bool TryGetAsset<T>(uint assetID, out T asset) where T : Asset
    {
        asset = null;
        return false;
    }

    public bool ContainsAssetInOpenArchives(uint assetID) => false;
}

public sealed class DefaultAssetVerificationService : IAssetVerificationService
{
    private readonly IArchiveContext archiveContext;
    private readonly Func<uint, bool> hasReferencesTo;

    public DefaultAssetVerificationService(
        IArchiveContext archiveContext,
        Func<uint, bool> hasReferencesTo = null)
    {
        this.archiveContext = archiveContext ?? HeadlessArchiveContext.Instance;
        this.hasReferencesTo = hasReferencesTo ?? (static id => Archives.AssetService.HasWhoTargets(id));
    }

    public bool AssetExists(uint assetID) => archiveContext.AssetExists(assetID);

    public bool HasReferencesTo(uint assetID) => hasReferencesTo(assetID);

    public void VerifyAssetReference(uint assetID, string propName, bool validReferenceRequired, List<string> result)
    {
        if (result == null)
            return;

        if (assetID != 0 && !AssetExists(assetID))
            result.Add($"Asset 0x{assetID:X8} referenced in {propName} was not found in any open archive.");
        if (validReferenceRequired && assetID == 0)
            result.Add($"{propName} is 0");
    }

    public void VerifyAsset(GenericAssetDataContainer container, List<string> result)
    {
        if (container == null || result == null)
            return;

        var typeProperties = container.GetType().GetProperties();

        foreach (var prop in typeProperties.Where(prop => prop.PropertyType.Equals(typeof(AssetID))))
            if (prop.GetCustomAttribute(typeof(IgnoreVerificationAttribute)) == null)
                VerifyAssetReference(
                    (AssetID)prop.GetValue(container),
                    prop.Name,
                    prop.GetCustomAttribute(typeof(ValidReferenceRequiredAttribute)) != null,
                    result);

        foreach (var gadc in typeProperties
            .Where(prop => typeof(GenericAssetDataContainer).IsAssignableFrom(prop.PropertyType))
            .Select(prop => (GenericAssetDataContainer)prop.GetValue(container)))
            gadc?.Verify(this, result);

        foreach (var prop in typeProperties.Where(prop => prop.PropertyType.Equals(typeof(AssetID[]))))
            if (prop.GetCustomAttribute(typeof(IgnoreVerificationAttribute)) == null)
            {
                var array = (AssetID[])prop.GetValue(container);
                if (array != null)
                {
                    bool required = prop.GetCustomAttribute(typeof(ValidReferenceRequiredAttribute)) != null;
                    foreach (var assetID in array)
                        VerifyAssetReference(assetID, prop.Name, required, result);
                }
            }

        foreach (var gadcs in typeProperties
            .Where(prop => prop.PropertyType.GetInterfaces().Any(i =>
                i.IsGenericType &&
                i.GetGenericTypeDefinition().Equals(typeof(IEnumerable<>)) &&
                typeof(GenericAssetDataContainer).IsAssignableFrom(i.GenericTypeArguments[0])))
            .Select(prop => (IEnumerable<GenericAssetDataContainer>)prop.GetValue(container)))
            if (gadcs != null)
                foreach (var gadc in gadcs)
                    gadc?.Verify(this, result);
    }
}

public static class AssetServices
{
    private static IArchiveContext archiveContext = HeadlessArchiveContext.Instance;
    private static IAssetVerificationService verificationService;

    public static IArchiveContext ArchiveContext
    {
        get => archiveContext;
        set
        {
            archiveContext = value ?? HeadlessArchiveContext.Instance;
            verificationService = null;
        }
    }

    public static IAssetVerificationService VerificationService
    {
        get => verificationService ??= new DefaultAssetVerificationService(archiveContext);
        set => verificationService = value;
    }

    public static IAssetEditorService EditorService { get; set; }

    public static ILinkEditorService LinkEditorService { get; set; }

    public static IAssetRenderInvalidator RenderInvalidator { get; set; }

    public static Func<bool> IsDarkModeProvider { get; set; } = static () => false;

    public static void Configure(
        IArchiveContext archiveContext = null,
        IAssetVerificationService verificationService = null,
        IAssetEditorService editorService = null,
        ILinkEditorService linkEditorService = null,
        IAssetRenderInvalidator renderInvalidator = null,
        Func<bool> isDarkModeProvider = null)
    {
        if (archiveContext != null)
            ArchiveContext = archiveContext;
        if (verificationService != null)
            VerificationService = verificationService;
        if (editorService != null)
            EditorService = editorService;
        if (linkEditorService != null)
            LinkEditorService = linkEditorService;
        if (renderInvalidator != null)
            RenderInvalidator = renderInvalidator;
        if (isDarkModeProvider != null)
            IsDarkModeProvider = isDarkModeProvider;
    }
}
