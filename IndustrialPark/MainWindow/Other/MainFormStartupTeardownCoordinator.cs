using System;
using System.Collections.Generic;

namespace IndustrialPark.MainWindow.Other;

internal static class MainFormStartupTeardownCoordinator
{
    public static void RunStartupWithRollback(
        Action startup,
        IReadOnlyList<Action> rollbackSteps,
        Action<Exception> onRollbackError = null)
    {
        ArgumentNullException.ThrowIfNull(startup);

        try
        {
            startup();
        }
        catch
        {
            RunTeardown(rollbackSteps, onRollbackError);
            throw;
        }
    }

    public static void RunStartupWithRollback(
        IReadOnlyList<Action> startupSteps,
        IReadOnlyList<Action> rollbackSteps,
        Action<Exception> onRollbackError = null)
    {
        try
        {
            if (startupSteps != null)
            {
                for (int i = 0; i < startupSteps.Count; i++)
                    startupSteps[i]?.Invoke();
            }
        }
        catch
        {
            RunTeardown(rollbackSteps, onRollbackError);
            throw;
        }
    }

    public static void RunTeardown(
        IReadOnlyList<Action> teardownSteps,
        Action<Exception> onStepError = null)
    {
        if (teardownSteps == null)
            return;

        for (int i = 0; i < teardownSteps.Count; i++)
        {
            Action step = teardownSteps[i];
            if (step == null)
                continue;

            try
            {
                step();
            }
            catch (Exception ex)
            {
                try
                {
                    onStepError?.Invoke(ex);
                }
                catch
                {
                }
            }
        }
    }
}
