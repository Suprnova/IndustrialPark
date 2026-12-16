namespace IndustrialPark.Archives.Container;

public static class ArchiveContainerAdapter
{
    public static IArchiveContainerAdapter Default { get; set; } = new EvilHopContainerAdapter();
}
