using EvilHop.Assets;
using IndustrialPark.Assets;
using System;
using System.Collections;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors.Dialogs
{
    internal static class CollectionEditorEnumChooser
    {
        public static (object selected, bool ok) ChooseEnumValue(Type enumType, IEnumerable allowedValues, IWin32Window owner)
        {
            if (enumType == typeof(ParticleCommandType))
            {
                var (selected, ok) = ChooseGeneric<ParticleCommandType>.Get(allowedValues.Cast<ParticleCommandType>(), owner);
                return (selected, ok);
            }

            if (enumType == typeof(ShrapnelAsset.FragmentKind))
            {
                var (selected, ok) = ChooseGeneric<ShrapnelAsset.FragmentKind>.Get(allowedValues.Cast<ShrapnelAsset.FragmentKind>(), owner);
                return (selected, ok);
            }

            if (enumType == typeof(UIMotionCommand.Command))
            {
                var (selected, ok) = ChooseGeneric<UIMotionCommand.Command>.Get(allowedValues.Cast<UIMotionCommand.Command>(), owner);
                return (selected, ok);
            }

            if (enumType == typeof(Platform))
            {
                var (selected, ok) = ChooseGeneric<Platform>.Get(allowedValues.Cast<Platform>(), owner);
                return (selected, ok);
            }

            return (null, false);
        }
    }
}
