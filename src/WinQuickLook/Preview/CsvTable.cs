using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

using WinQuickLook.Preview.Handlers;

namespace WinQuickLook.Preview;

// Unusual input throws InvalidDataException, which falls back to the plain text preview.
internal static class CsvTable
{
    private const int LongCell = 60;
    private const int MaxAlignedColumns = 256;

    private const string Styles = """
        <style>
        body { margin:0; font:14px/20px "Segoe UI Variable Text","Segoe UI",sans-serif; color:light-dark(#1b1b1b,#fff) }
        table { border-collapse:separate; border-spacing:0; min-width:100% }
        th,td { padding:6px 16px; text-align:left; vertical-align:top; white-space:pre;
                border-bottom:1px solid light-dark(#0000000f,#ffffff15) }
        thead th { position:sticky; top:0; font-weight:600; background:light-dark(#f3f3f3,#2b2b2b) }
        tr > :first-child { width:1px; color:light-dark(#5d5d5d,#c5c5c5); font-size:12px; font-weight:400;
                            text-align:right; user-select:none }
        .w { white-space:pre-wrap; min-width:360px; overflow-wrap:anywhere }
        </style>
        """;

    public static string Render(string text, string extension)
    {
        var rows = Parse(text, extension.Equals(".tsv", StringComparison.OrdinalIgnoreCase) ? '\t' : DetectSeparator(text));
        var width = rows.Count == 0 ? 0 : rows.Max(row => row.Count);
        if (width < 2)
        {
            throw new InvalidDataException("The file has no columns.");
        }

        var header = !rows[0].Any(IsNumber);
        var body = header ? rows.Skip(1).ToList() : rows;
        var html = new StringBuilder(DocumentPreviewHandler.Surface).Append(Styles);

        // Align whole columns in CSS. A class on every cell could exceed the document limit.
        html.Append("<style>");
        for (var i = 0; i < Math.Min(width, MaxAlignedColumns); i++)
        {
            var values = body.Where(row => i < row.Count && row[i].Length > 0).Select(row => row[i]);
            if (values.Any() && values.All(IsNumber))
            {
                html.Append(CultureInfo.InvariantCulture, $"tr > :nth-child({i + 2}) {{ text-align:right; font-variant-numeric:tabular-nums }}\n");
            }
        }

        html.Append("</style><table>");
        if (header)
        {
            html.Append("<thead><tr><th>");
            foreach (var cell in rows[0])
            {
                html.Append("<th>").Append(WebUtility.HtmlEncode(cell));
            }
        }

        html.Append("<tbody>");
        for (var i = 0; i < body.Count; i++)
        {
            html.Append("<tr><td>").Append(i + 1);
            foreach (var cell in body[i])
            {
                html.Append(cell.Length > LongCell ? "<td class=w>" : "<td>").Append(WebUtility.HtmlEncode(cell));
            }
        }

        return html.Append("</table>").ToString();
    }

    private static bool IsNumber(string value) => double.TryParse(value, NumberStyles.Number | NumberStyles.AllowExponent,
        CultureInfo.InvariantCulture, out var number) && double.IsFinite(number);

    // Excel writes semicolons in locales that use a decimal comma.
    internal static char DetectSeparator(string text)
    {
        var (commas, semicolons, tabs) = (0, 0, 0);
        var quoted = false;
        foreach (var character in text)
        {
            if (character == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted)
            {
                if (character == '\n')
                {
                    break;
                }

                commas += character == ',' ? 1 : 0;
                semicolons += character == ';' ? 1 : 0;
                tabs += character == '\t' ? 1 : 0;
            }
        }

        return semicolons > commas && semicolons >= tabs ? ';' : tabs > commas ? '\t' : ',';
    }

    internal static List<List<string>> Parse(string text, char separator)
    {
        List<List<string>> rows = [];
        List<string> row = [];
        var cell = new StringBuilder();
        var quoted = false;

        void EndRow()
        {
            row.Add(cell.ToString());
            cell.Clear();
            // Skip blank lines.
            if (row.Count > 1 || row[0].Length > 0)
            {
                rows.Add(row);
            }

            row = [];
        }

        for (var i = 0; i < text.Length; i++)
        {
            var character = text[i];
            if (quoted)
            {
                if (character != '"')
                {
                    cell.Append(character);
                }
                else if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else
                {
                    quoted = false;
                }
            }
            else if (character == '"' && cell.Length == 0)
            {
                quoted = true;
            }
            else if (character == separator)
            {
                row.Add(cell.ToString());
                cell.Clear();
            }
            else if (character is '\n' or '\r')
            {
                EndRow();
            }
            else
            {
                cell.Append(character);
            }
        }

        if (quoted)
        {
            throw new InvalidDataException("A quoted value is not closed.");
        }

        EndRow();
        return rows;
    }
}
