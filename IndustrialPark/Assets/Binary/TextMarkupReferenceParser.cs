using System;
using System.Collections.Generic;

namespace IndustrialPark.Assets
{
    public static class TextMarkupReferenceParser
    {
        public static IReadOnlyList<string> ExtractAssetNames(string text)
        {
            if (string.IsNullOrEmpty(text))
                return Array.Empty<string>();

            List<string> assetNames = null;
            int length = text.Length;

            for (int i = 0; i < length; i++)
            {
                char ch = text[i];
                if (ch != '{' && ch != ';')
                    continue;

                string assetName = null;

                if (ch == '{')
                {
                    if (i + 8 < length && text.AsSpan(i, 8).SequenceEqual("{insert:"))
                    {
                        int end = text.IndexOf('}', i + 8);
                        if (end > i + 8)
                            assetName = text.Substring(i + 8, end - (i + 8));
                    }
                    else if (i + 3 < length && text.AsSpan(i, 3).SequenceEqual("{i:"))
                    {
                        int end = text.IndexOf('}', i + 3);
                        if (end > i + 3)
                            assetName = text.Substring(i + 3, end - (i + 3));
                    }
                    else if (i + 5 < length && text.AsSpan(i, 5).SequenceEqual("{tex:"))
                    {
                        int relEnd = text.AsSpan(i + 5).IndexOfAny('}', ';');
                        if (relEnd > 0)
                            assetName = text.Substring(i + 5, relEnd);
                    }
                    else if (i + 7 < length && text.AsSpan(i, 7).SequenceEqual("{sound:"))
                    {
                        int relEnd = text.AsSpan(i + 7).IndexOfAny('}', ';');
                        if (relEnd > 0)
                            assetName = text.Substring(i + 7, relEnd);
                    }
                    else if (i + 7 < length && text.AsSpan(i, 7).SequenceEqual("{timer:"))
                    {
                        int end = text.IndexOf('}', i + 7);
                        if (end > i + 7)
                            assetName = text.Substring(i + 7, end - (i + 7));
                    }
                }
                else if (i + 9 < length && text.AsSpan(i, 9).SequenceEqual(";speaker="))
                {
                    int end = text.IndexOf('}', i + 9);
                    if (end > i + 9)
                        assetName = text.Substring(i + 9, end - (i + 9));
                }

                if (!string.IsNullOrEmpty(assetName))
                {
                    assetNames ??= new List<string>();
                    assetNames.Add(assetName);
                }
            }

            return assetNames ?? (IReadOnlyList<string>)Array.Empty<string>();
        }
    }
}
