using System;
using IndustrialPark.Undo.Actions;

namespace IndustrialPark.Undo;

internal interface IUndoTransactionTarget
{
    bool IsTargetBusyOrClosing(MultiAction action);
    IDisposable BeginMutationBatches(MultiAction action);
}
