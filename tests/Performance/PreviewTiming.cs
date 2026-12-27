using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace WinQuickLook;

// Compiled only into the benchmark copy. QPC is shared with the input driver.
// Carry markers across Task.Run without mixing in an abandoned request.
internal sealed class PreviewTiming(int id)
{
    private static readonly AsyncLocal<PreviewTiming?> s_current = new();
    private readonly int _index = id;
    private readonly StringBuilder _record = new StringBuilder().Append(id);
    private static readonly string? s_folder = Environment.GetEnvironmentVariable("WQL_PERF_FOLDER");
    private static StreamWriter? s_output;

    public static bool ReuseCode { get; } = Environment.GetEnvironmentVariable("WINQUICKLOOK_REUSE_CODE_VIEWS") == "1";

    public static void Begin(string path)
    {
        if (s_folder is null || Path.GetDirectoryName(path) != s_folder ||
            !int.TryParse(Path.GetFileNameWithoutExtension(path), out var id))
        {
            return;
        }

        s_current.Value = new PreviewTiming(id);
        Mark("Request");
    }

    public static void Mark(string phase) =>
        s_current.Value?._record.Append(' ').Append(phase).Append('=').Append(Stopwatch.GetTimestamp());

    // WebView2 need not expose its DOM through UI Automation. Paint the seven-bit
    // sample index in the document itself, between two contrasting guard bands.
    public static string Stripe()
    {
        if (s_current.Value is not { } record)
        {
            return "";
        }

        var id = record._index;
        var css = new StringBuilder("<style>body::after{content:'';position:fixed;top:0;left:0;width:200px;height:14px;z-index:1000;background:linear-gradient(to right");
        for (var i = 0; i < 10; i++)
        {
            var red = i == 0 || (i >= 2 && i <= 8 && (id & (1 << (i - 2))) != 0);
            css.Append(red ? ",red " : ",cyan ").Append(i * 20).Append("px ").Append((i + 1) * 20).Append("px");
        }

        return css.Append(")}</style>").ToString();
    }

    public static void Publish()
    {
        if (s_current.Value is not { } record)
        {
            return;
        }

        Mark("Ready");
        // Only the UI thread publishes. Never log file names, paths or content.
        s_output ??= new StreamWriter(Environment.GetEnvironmentVariable("WQL_PERF_LOG")!) { AutoFlush = true };
        s_output.WriteLine(record._record);
    }
}
