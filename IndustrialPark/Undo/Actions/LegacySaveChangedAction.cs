using IndustrialPark.Archives;

namespace IndustrialPark.Undo.Actions;

public class LegacySaveChangedAction : IReversibleAction
{
    private readonly Archive archive;
    private readonly bool previousValue;
    private readonly bool newValue;

    public LegacySaveChangedAction(Archive archive, bool previousValue, bool newValue)
    {
        this.archive = archive;
        this.previousValue = previousValue;
        this.newValue = newValue;
    }

    public void Redo()
    {
        archive.LegacySave = newValue;
    }

    public void Undo()
    {
        archive.LegacySave = previousValue;
    }

    public override string ToString() =>
        $"Legacy Save {(newValue ? "enabled" : "disabled")}";
}
