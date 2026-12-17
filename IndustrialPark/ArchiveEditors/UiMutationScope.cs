namespace IndustrialPark.ArchiveEditors;

/// <summary>
/// Disposable reentrancy guard that sets a UI mutation flag to <see langword="true"/>
/// for the lifetime of the scope and restores its previous value on disposal.
/// </summary>
internal ref struct UiMutationScope
{
    private ref bool flag;
    private readonly bool previousValue;
    private bool active;

    private UiMutationScope(ref bool flag)
    {
        this.flag = ref flag;
        previousValue = flag;
        flag = true;
        active = true;
    }

    public static UiMutationScope Enter(ref bool flag) => new(ref flag);

    public void Dispose()
    {
        if (!active)
            return;

        active = false;
        flag = previousValue;
    }
}
