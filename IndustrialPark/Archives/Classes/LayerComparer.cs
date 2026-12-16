using System.Collections.Generic;

namespace IndustrialPark.Archives
{
    public class LayerComparer : IComparer<int>, IComparer<LayerType>
    {
        private readonly GameVersion game;

        public LayerComparer(GameVersion game)
        {
            this.game = game;
        }

        private static readonly List<LayerType> layerOrder =
        [
            LayerType.Texture,
            LayerType.TextureStream,
            LayerType.BSP,
            LayerType.JSPInfo,
            LayerType.Model,
            LayerType.Animation,
            LayerType.Default,
            LayerType.Cutscene,
            LayerType.SRAM,
            LayerType.SoundTable,
            LayerType.CutsceneTable,
        ];

        public int Compare(LayerType l1, LayerType l2)
        {
            if (l1 == l2)
                return 0;

            if (game >= GameVersion.Incredibles &&
                ((l1 == LayerType.BSP && l2 == LayerType.JSPInfo) || (l1 == LayerType.JSPInfo && l2 == LayerType.BSP)))
                return 0;

            int i1 = layerOrder.IndexOf(l1);
            int i2 = layerOrder.IndexOf(l2);
            if (i1 >= 0 && i2 >= 0)
                return i1 > i2 ? 1 : -1;

            return 0;
        }

        public int Compare(int l1, int l2)
        {
            if (l1 == l2)
                return 0;

            return Compare(
                LayerService.LayerTypeSpecificToGeneric(l1, game),
                LayerService.LayerTypeSpecificToGeneric(l2, game));
        }
    }
}
