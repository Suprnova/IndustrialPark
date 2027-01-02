using EvilHop.Assets;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Windows.Forms.Design;
using IndustrialPark.Assets;
using EvilLink = EvilHop.Assets.Link;
using Link = IndustrialPark.Assets.Link;

namespace IndustrialPark.AssetEditors
{
    public class LinkListEditor : UITypeEditor
    {
        public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext context)
        {
            return UITypeEditorEditStyle.Modal;
        }

        public override object EditValue(ITypeDescriptorContext context, IServiceProvider provider, object value)
        {
            var linkEditorService = ResolveLinkEditorService(provider);
            if (linkEditorService == null)
                return value;

            Type propertyType = MultiTargetEditorHelper.ResolvePropertyType(context, value);

            if (value is Link[] || (value == null && propertyType == typeof(Link[])))
            {
                Link[] seedLinks = value as Link[];
                if (seedLinks == null &&
                    MultiTargetEditorHelper.TryGetFirstTargetPropertyValue(context, out object firstTargetValue))
                {
                    seedLinks = firstTargetValue as Link[];
                }
                seedLinks ??= Array.Empty<Link>();

                LinkEditContext editContext = LinkEditContextResolver.ResolveLinkContext(context, provider);
                var newLinks = linkEditorService.EditLinks(editContext.Game, seedLinks, editContext.LinkType, editContext.OwnerAssetID);
                if (newLinks == null)
                    return value;

                foreach (var link in newLinks)
                    if (link != null)
                        link.LinkType = editContext.LinkType;

                if (TryApplyLegacyLinksToMultiTargets(context, newLinks))
                {
                    NotifyInPlaceChange(provider);
                    return value;
                }

                return newLinks;
            }

            if (value is IList<EvilLink> || (value == null && propertyType != null && typeof(IList<EvilLink>).IsAssignableFrom(propertyType)))
            {
                LinkEditContext editContext = LinkEditContextResolver.ResolveLinkContext(context, provider);
                bool isBigEndian = editContext.IsBigEndian;
                return EditEvilHopList<EvilLink>(
                    context,
                    provider,
                    value,
                    propertyType,
                    linkEditorService,
                    editContext,
                    editContext.LinkType,
                    list => LinkListCodec.ToIndustrialParkLinks(list, editContext.Game, editContext.LinkType, isBigEndian),
                    links => LinkListCodec.ToEvilHopLinks(links, isBigEndian));
            }

            if (value is IList<ScriptAsset.ScriptEvent> || (value == null && propertyType != null && typeof(IList<ScriptAsset.ScriptEvent>).IsAssignableFrom(propertyType)))
            {
                LinkEditContext editContext = LinkEditContextResolver.ResolveLinkContext(context, provider);
                bool isBigEndian = editContext.IsBigEndian;
                LinkType linkType = editContext.LinkType == LinkType.Normal
                    ? (editContext.Game >= GameVersion.ROTU ? LinkType.TimedRotu : LinkType.Timed)
                    : editContext.LinkType;
                return EditEvilHopList<ScriptAsset.ScriptEvent>(
                    context,
                    provider,
                    value,
                    propertyType,
                    linkEditorService,
                    editContext,
                    linkType,
                    list => LinkListCodec.ToIndustrialParkScriptLinks(list, editContext.Game, linkType, isBigEndian),
                    links => LinkListCodec.ToEvilHopScriptEvents(links, isBigEndian));
            }

            if (value is IList<ProgressScriptAsset.ProgressEvent> || (value == null && propertyType != null && typeof(IList<ProgressScriptAsset.ProgressEvent>).IsAssignableFrom(propertyType)))
            {
                LinkEditContext editContext = LinkEditContextResolver.ResolveLinkContext(context, provider);
                bool isBigEndian = editContext.IsBigEndian;
                return EditEvilHopList<ProgressScriptAsset.ProgressEvent>(
                    context,
                    provider,
                    value,
                    propertyType,
                    linkEditorService,
                    editContext,
                    LinkType.Progress,
                    list => LinkListCodec.ToIndustrialParkProgressLinks(list, editContext.Game, isBigEndian),
                    links => LinkListCodec.ToEvilHopProgressEvents(links, isBigEndian));
            }

            return value;
        }

        private static object EditEvilHopList<T>(
            ITypeDescriptorContext context,
            IServiceProvider provider,
            object value,
            Type propertyType,
            ILinkEditorService linkEditorService,
            LinkEditContext editContext,
            LinkType linkType,
            Func<IList<T>, Link[]> toLegacyLinks,
            Func<Link[], List<T>> toEvilHopItems)
        {
            List<IList<T>> targetLists = CollectMutableTargetLists<T>(context, value);
            IList<T> seedList = value as IList<T> ?? (targetLists.Count > 0 ? targetLists[0] : null);
            Link[] legacyLinks = toLegacyLinks(seedList);

            Link[] newLinks = linkEditorService.EditLinks(editContext.Game, legacyLinks, linkType, editContext.OwnerAssetID);
            if (newLinks == null)
                return value;

            if (targetLists.Count > 0)
            {
                for (int i = 0; i < targetLists.Count; i++)
                {
                    IList<T> targetList = targetLists[i];
                    List<T> converted = toEvilHopItems(newLinks);
                    targetList.Clear();
                    foreach (T convertedItem in converted)
                        targetList.Add(convertedItem);
                }

                NotifyInPlaceChange(provider);

                if (targetLists.Count > 1 && context?.PropertyDescriptor is { IsReadOnly: false })
                    return value;

                return value ?? targetLists[0];
            }

            return ConvertToTargetCollection(toEvilHopItems(newLinks), value, propertyType);
        }

        private static List<IList<T>> CollectMutableTargetLists<T>(ITypeDescriptorContext context, object value)
        {
            var result = new List<IList<T>>();
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);

            IReadOnlyList<object> rawTargets = MultiTargetEditorHelper.GetRawTargets(context);
            for (int i = 0; i < rawTargets.Count; i++)
            {
                if (MultiTargetEditorHelper.TryGetTargetPropertyValue(context, rawTargets[i], out object targetValue) &&
                    targetValue is IList<T> targetList &&
                    !targetList.IsReadOnly &&
                    seen.Add(targetList))
                {
                    result.Add(targetList);
                }
            }

            if (result.Count == 0 && value is IList<T> valueList && !valueList.IsReadOnly && seen.Add(valueList))
                result.Add(valueList);

            return result;
        }

        private static bool TryApplyLegacyLinksToMultiTargets(ITypeDescriptorContext context, Link[] newLinks)
        {
            IReadOnlyList<object> rawTargets = MultiTargetEditorHelper.GetRawTargets(context);
            if (rawTargets.Count <= 1)
                return false;

            var writableTargets = new List<(PropertyDescriptor Descriptor, object Owner)>(rawTargets.Count);
            for (int i = 0; i < rawTargets.Count; i++)
            {
                if (MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(
                        context?.PropertyDescriptor,
                        rawTargets[i],
                        out PropertyDescriptor targetProp,
                        out object owner) &&
                    !targetProp.IsReadOnly)
                {
                    writableTargets.Add((targetProp, owner));
                }
            }

            if (writableTargets.Count <= 1)
                return false;

            for (int i = 0; i < writableTargets.Count; i++)
            {
                Link[] targetLinks = LinkListCodec.CloneLegacyLinks(newLinks);
                writableTargets[i].Descriptor.SetValue(writableTargets[i].Owner, targetLinks);
            }

            return true;
        }

        private static object ConvertToTargetCollection<T>(List<T> converted, object originalValue, Type propertyType)
        {
            if (originalValue is T[] || propertyType == typeof(T[]))
                return converted.ToArray();

            if (propertyType != null &&
                !propertyType.IsInstanceOfType(converted) &&
                !propertyType.IsAbstract &&
                !propertyType.IsInterface &&
                typeof(IList<T>).IsAssignableFrom(propertyType) &&
                propertyType.GetConstructor(Type.EmptyTypes) != null &&
                Activator.CreateInstance(propertyType) is IList<T> created &&
                !created.IsReadOnly)
            {
                foreach (T item in converted)
                    created.Add(item);
                return created;
            }

            return converted;
        }

        private static void NotifyInPlaceChange(IServiceProvider provider)
        {
            if (provider?.GetService(typeof(IAssetPropertyChangeNotifier)) is IAssetPropertyChangeNotifier notifier)
                notifier.NotifyPropertyChanged();
        }

        private static ILinkEditorService ResolveLinkEditorService(IServiceProvider provider)
        {
            var linkEditorService = provider?.GetService(typeof(ILinkEditorService)) as ILinkEditorService;
            if (linkEditorService != null)
                return linkEditorService;

            var winFormsService = provider?.GetService(typeof(IWindowsFormsEditorService)) as IWindowsFormsEditorService;
            if (winFormsService == null)
                return null;

            return AssetServices.LinkEditorService;
        }

        // Backward-compatible internal forwarding facades for existing tests
        internal static LinkEditContext ResolveLinkContext(ITypeDescriptorContext context, IServiceProvider provider) =>
            LinkEditContextResolver.ResolveLinkContext(context, provider);

        internal static Link[] CloneLegacyLinks(Link[] links) =>
            LinkListCodec.CloneLegacyLinks(links);

        internal static Link[] ToIndustrialParkLinks(IList<EvilLink> evilLinks, GameVersion game, LinkType linkType, bool isBigEndian = false) =>
            LinkListCodec.ToIndustrialParkLinks(evilLinks, game, linkType, isBigEndian);

        internal static List<EvilLink> ToEvilHopLinks(Link[] links, bool isBigEndian = false) =>
            LinkListCodec.ToEvilHopLinks(links, isBigEndian);

        internal static Link[] ToIndustrialParkScriptLinks(IList<ScriptAsset.ScriptEvent> scriptEvents, GameVersion game, LinkType linkType, bool isBigEndian = false) =>
            LinkListCodec.ToIndustrialParkScriptLinks(scriptEvents, game, linkType, isBigEndian);

        internal static List<ScriptAsset.ScriptEvent> ToEvilHopScriptEvents(Link[] links, bool isBigEndian = false) =>
            LinkListCodec.ToEvilHopScriptEvents(links, isBigEndian);

        internal static Link[] ToIndustrialParkProgressLinks(IList<ProgressScriptAsset.ProgressEvent> progressEvents, GameVersion game, bool isBigEndian = false) =>
            LinkListCodec.ToIndustrialParkProgressLinks(progressEvents, game, isBigEndian);

        internal static List<ProgressScriptAsset.ProgressEvent> ToEvilHopProgressEvents(Link[] links, bool isBigEndian = false) =>
            LinkListCodec.ToEvilHopProgressEvents(links, isBigEndian);
    }
}
