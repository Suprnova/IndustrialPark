using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace IndustrialPark.Other;

public class Logger
{
    public delegate void OutputHandler(string message, bool important);
    public event OutputHandler Output;
    public event Action<string, bool> EntryLogged;
    public event Action Cleared;

    private readonly object syncRoot = new object();
    private readonly StringBuilder buffer = new StringBuilder();
    private long resetGeneration;

    public List<string> Lines { get; private set; } = new List<string>();

    public Logger()
    {
    }

    public void Subscribe(OutputHandler action)
    {
        lock (syncRoot)
        {
            Output += action;
        }
    }

    public void Unsubscribe(OutputHandler action)
    {
        lock (syncRoot)
        {
            Output -= action;
        }
    }

    public string Get()
    {
        lock (syncRoot)
        {
            return buffer.ToString();
        }
    }

    internal string GetDelta(
        int syncedLineCount,
        long syncedGeneration,
        out int newLineCount,
        out long newGeneration,
        out bool requiresReplace)
    {
        lock (syncRoot)
        {
            newLineCount = Lines.Count;
            newGeneration = resetGeneration;

            if (syncedGeneration != resetGeneration || syncedLineCount < 0 || syncedLineCount > Lines.Count)
            {
                requiresReplace = true;
                return buffer.ToString();
            }

            requiresReplace = false;
            if (syncedLineCount == Lines.Count)
                return string.Empty;

            if (syncedLineCount == 0)
                return buffer.ToString();

            if (syncedLineCount == Lines.Count - 1)
                return string.Concat("\n\n", Lines[syncedLineCount]);

            int estimatedCapacity = 0;
            for (int i = syncedLineCount; i < Lines.Count; i++)
                estimatedCapacity += 2 + (Lines[i]?.Length ?? 0);

            var delta = new StringBuilder(estimatedCapacity);
            for (int i = syncedLineCount; i < Lines.Count; i++)
            {
                delta.Append("\n\n");
                if (Lines[i] != null)
                    delta.Append(Lines[i]);
            }

            return delta.ToString();
        }
    }

    private void AppendEntry(string message, bool important)
    {
        OutputHandler outputHandlers;
        Action<string, bool> entryLoggedHandlers;
        string fullText = null;

        lock (syncRoot)
        {
            Lines.Add(message);
            if (Lines.Count > 1)
                buffer.Append("\n\n");
            if (message != null)
                buffer.Append(message);

            outputHandlers = Output;
            entryLoggedHandlers = EntryLogged;
            if (outputHandlers != null)
                fullText = buffer.ToString();
        }

        entryLoggedHandlers?.Invoke(message, important);
        outputHandlers?.Invoke(fullText, important);
    }

    public void Log(string message, bool important = false)
    {
        AppendEntry(message, important);
    }

    public void Log(ArchiveEditor archiveEditor, string message, bool important = false)
    {
        AppendEntry($"[{Path.GetFileName(archiveEditor.archive?.CurrentFilePath ?? "Empty")}]: {message}", important);
    }

    public void Log(Archive archive, string message, bool important = false)
    {
        AppendEntry($"[{Path.GetFileName(archive?.CurrentFilePath ?? "Empty")}]: {message}", important);
    }

    public void Clear()
    {
        OutputHandler outputHandlers;
        Action clearedHandlers;

        lock (syncRoot)
        {
            Lines.Clear();
            buffer.Clear();
            resetGeneration++;
            outputHandlers = Output;
            clearedHandlers = Cleared;
        }

        clearedHandlers?.Invoke();
        outputHandlers?.Invoke(string.Empty, false);
    }
}
