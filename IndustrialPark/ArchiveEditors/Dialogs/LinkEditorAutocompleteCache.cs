using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors.Dialogs
{
    internal static class LinkEditorAutocompleteCache
    {
        private static readonly ConcurrentDictionary<Type, (object[] Values, AutoCompleteStringCollection AutoComplete)> cachedEventEnums = new();

        private static AutoCompleteStringCollection cachedSourceObjects;
        private static AutoCompleteStringCollection cachedSourceAll;
        private static bool autocompleteCacheValid;
        private static bool autocompleteCacheLegacy;
        private static ArchiveEditorManager subscribedArchiveManager;
        private static bool applicationExitSubscribed;

        internal static Type GetEventEnumType(GameVersion game) => game switch
        {
            GameVersion.N100F => typeof(N100FEvent),
            GameVersion.BFBB => typeof(BFBBEvent),
            GameVersion.TSSM => typeof(TSSMEvent),
            GameVersion.Incredibles => typeof(IncrediblesEvent),
            GameVersion.ROTU => typeof(ROTUEvent),
            _ => typeof(RatatouilleEvent)
        };

        internal static (object[] Values, AutoCompleteStringCollection AutoComplete) GetEventEnumCache(GameVersion game)
        {
            Type enumType = GetEventEnumType(game);
            return cachedEventEnums.GetOrAdd(enumType, static type =>
            {
                Array rawValues = Enum.GetValues(type);
                var values = new object[rawValues.Length];
                var names = new string[rawValues.Length];
                for (int i = 0; i < rawValues.Length; i++)
                {
                    object value = rawValues.GetValue(i);
                    values[i] = value;
                    names[i] = value.ToString();
                }

                var autoComplete = new AutoCompleteStringCollection();
                if (names.Length > 0)
                    autoComplete.AddRange(names);

                return (values, autoComplete);
            });
        }

        internal static bool IsSubscribedTo(ArchiveEditorManager manager) =>
            manager != null && ReferenceEquals(subscribedArchiveManager, manager);

        internal static void InvalidateAutocompleteCache()
        {
            autocompleteCacheValid = false;
            cachedSourceObjects = null;
            cachedSourceAll = null;
        }

        internal static void DetachAutocompleteCache()
        {
            if (subscribedArchiveManager != null)
            {
                subscribedArchiveManager.AssetReferencesChanged -= InvalidateAutocompleteCache;
                subscribedArchiveManager = null;
            }

            if (applicationExitSubscribed)
            {
                Application.ApplicationExit -= OnApplicationExit;
                applicationExitSubscribed = false;
            }

            InvalidateAutocompleteCache();
        }

        private static void OnApplicationExit(object sender, EventArgs e) => DetachAutocompleteCache();

        internal static (AutoCompleteStringCollection Objects, AutoCompleteStringCollection All) GetAutocompleteSources()
        {
            var currentManager = Program.ArchiveManager;
            if (!ReferenceEquals(subscribedArchiveManager, currentManager))
            {
                if (subscribedArchiveManager != null)
                    subscribedArchiveManager.AssetReferencesChanged -= InvalidateAutocompleteCache;

                subscribedArchiveManager = currentManager;

                if (subscribedArchiveManager != null)
                {
                    subscribedArchiveManager.AssetReferencesChanged += InvalidateAutocompleteCache;
                    if (!applicationExitSubscribed)
                    {
                        Application.ApplicationExit += OnApplicationExit;
                        applicationExitSubscribed = true;
                    }
                }

                InvalidateAutocompleteCache();
            }

            bool legacy = HexUIntTypeConverter.Legacy;
            var objects = cachedSourceObjects;
            var all = cachedSourceAll;
            if (!autocompleteCacheValid || autocompleteCacheLegacy != legacy || objects == null || all == null)
            {
                var sourceObjects = new AutoCompleteStringCollection();
                var sourceAll = new AutoCompleteStringCollection();

                if (!legacy && currentManager != null)
                {
                    var objectNames = new List<string>();
                    var allNames = new List<string>();

                    foreach (ArchiveEditor ae in currentManager.ArchiveEditors)
                    {
                        foreach (AssetHost host in ae.archive?.Hosts ?? [])
                        {
                            allNames.Add(host.AssetName);

                            if (host.LegacyAsset is BaseAsset || host.EvilHopAsset is EvilHop.Assets.BaseAsset)
                                objectNames.Add(host.AssetName);
                        }
                    }

                    if (objectNames.Count > 0)
                        sourceObjects.AddRange(objectNames.ToArray());
                    if (allNames.Count > 0)
                        sourceAll.AddRange(allNames.ToArray());
                }

                cachedSourceObjects = sourceObjects;
                cachedSourceAll = sourceAll;
                autocompleteCacheLegacy = legacy;
                autocompleteCacheValid = true;
                return (sourceObjects, sourceAll);
            }

            return (objects, all);
        }
    }
}
