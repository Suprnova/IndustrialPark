using System;
using System.Diagnostics;

namespace IndustrialPark.Rendering;

/// <summary>
/// Helper to count frame per seconds
/// </summary>
public class SharpFPS
{
    /// <summary>
    /// Last computed FPS
    /// </summary>
    public int FPS { get; private set; }

    private int n1;
    private long timeout;

    private readonly Stopwatch watch;
    private readonly Func<long> elapsedMillisecondsProvider;

    /// <summary>
    /// Constructor
    /// </summary>
    public SharpFPS()
    {
        watch = new Stopwatch();
        elapsedMillisecondsProvider = () => watch.ElapsedMilliseconds;
        Reset();
    }

    /// <summary>
    /// Constructor accepting an injectable elapsed-millisecond clock for deterministic testing.
    /// </summary>
    public SharpFPS(Func<long> elapsedMillisecondsProvider)
    {
        this.elapsedMillisecondsProvider = elapsedMillisecondsProvider ?? throw new ArgumentNullException(nameof(elapsedMillisecondsProvider));
        Reset();
    }

    /// <summary>
    /// Reset Counter
    /// </summary>
    public void Reset()
    {
        watch?.Reset();
        n1 = 0;
        timeout = elapsedMillisecondsProvider();
        FPS = 0;
        watch?.Start();
    }

    /// <summary>
    /// Update counter. This must be executed every frame in render loop
    /// </summary>
    public void Update()
    {
        n1++;
        long now = elapsedMillisecondsProvider();
        if (now - timeout >= 1000)
        {
            FPS = n1;
            n1 = 0;
            timeout = now;
        }
    }
}
