using System;

namespace IndustrialPark.Other.Async;

public sealed record OperationProgress
{
    public int Completed { get; }
    public int Total { get; }
    public string Status { get; }

    public bool IsIndeterminate => Total <= 0;

    public double Fraction => Total <= 0
        ? 0.0
        : Math.Clamp((double)Completed / Total, 0.0, 1.0);

    public int Percent => Total <= 0
        ? 0
        : (int)Math.Clamp(Math.Round(100.0 * Completed / Total), 0, 100);

    public OperationProgress(int completed, int total, string status = "")
    {
        Completed = Math.Max(0, completed);
        Total = Math.Max(0, total);
        Status = status ?? string.Empty;
    }

    public static OperationProgress Indeterminate(string status = "") =>
        new(0, 0, status);

    public static OperationProgress Create(int completed, int total, string status = "") =>
        new(completed, total, status);
}
