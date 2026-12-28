using System;
using System.Collections.Generic;
using System.Threading;

namespace WinQuickLook.Preview;

internal sealed record DelimitedTable(string[][] Rows, bool Truncated)
{
    internal const int MaxRows = 40;
    internal const int MaxColumns = 12;
    internal const int MaxCellLength = 512;

    private enum Field { Plain, Quoted, Closed }

    // A null result keeps the original text preview, including its byte-limit warning.
    public static DelimitedTable? Parse(string text, char separator, bool truncated, CancellationToken token)
    {
        var rows = new List<string[]>();
        var cells = new List<string>(MaxColumns);
        var partial = truncated;
        var field = Field.Plain;
        var start = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var end = i == text.Length;
            // Only a real EOF can terminate a record without a newline.
            if (end && (truncated || (start == i && cells.Count == 0)))
            {
                break;
            }

            if (rows.Count == MaxRows)
            {
                partial = true;
                break;
            }

            var c = end ? '\n' : text[i];
            if (field == Field.Quoted)
            {
                if (end)
                {
                    return null;
                }

                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        i++;
                    }
                    else
                    {
                        field = Field.Closed;
                    }
                }

                continue;
            }

            if (c != separator && c is not ('\r' or '\n'))
            {
                if (field == Field.Closed || (c == '"' && i != start))
                {
                    return null;
                }

                if (c == '"')
                {
                    field = Field.Quoted;
                }

                continue;
            }

            // Still scan hidden columns for quoted newlines and the end of the record.
            if (cells.Count < MaxColumns)
            {
                cells.Add(ReadCell(text.AsSpan(start, i - start), field == Field.Closed, ref partial));
            }
            else
            {
                partial = true;
            }

            if (c != separator)
            {
                rows.Add([.. cells]);
                cells.Clear();
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }
            }

            field = Field.Plain;
            start = i + 1;
        }

        return rows.Count == 0 ? null : new DelimitedTable([.. rows], partial);
    }

    private static string ReadCell(ReadOnlySpan<char> field, bool quoted, ref bool partial)
    {
        // Even if every character is an escaped quote, this prefix covers the entire visible cell.
        var content = quoted ? field[1..^1] : field;
        var value = content[..Math.Min(content.Length, MaxCellLength * 2 + 1)].ToString();
        if (quoted)
        {
            value = value.Replace("\"\"", "\"");
        }

        if (value.Length <= MaxCellLength)
        {
            return value;
        }

        partial = true;
        var length = MaxCellLength - 1;
        if (char.IsHighSurrogate(value[length - 1]))
        {
            length--;
        }

        return value[..length] + "…";
    }
}
