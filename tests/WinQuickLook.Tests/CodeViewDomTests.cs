using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

using WinQuickLook.Components;
using WinQuickLook.Preview.Handlers;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class CodeViewDomTests
{
    [Fact]
    public async Task SuccessiveCommitsMatchFreshDocumentsAndResetTheViewport()
    {
        var edge = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "Microsoft", "Edge", "Application", "msedge.exe");
        Assert.SkipUnless(File.Exists(edge), "The DOM regression test requires Microsoft Edge.");

        var directory = Directory.CreateTempSubdirectory("WinQuickLook-Dom-");
        try
        {
            var token = TestContext.Current.CancellationToken;
            var page = Path.Combine(directory.FullName, "test.html");
            await File.WriteAllTextAsync(page, TestPage(), token);
            var start = new ProcessStartInfo(edge)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                ArgumentList =
                {
                    "--headless", "--log-level=3", "--no-first-run", "--disable-background-networking", "--dump-dom",
                    "--window-size=800,600", "--virtual-time-budget=3000",
                    $"--user-data-dir={Path.Combine(directory.FullName, "profile")}", new Uri(page).AbsoluteUri
                }
            };
            // An inherited compatibility layer makes Edge relaunch without the redirected stdout pipe.
            start.Environment.Remove("__COMPAT_LAYER");
            using var process = Process.Start(start)!;
            try
            {
                var output = process.StandardOutput.ReadToEndAsync(token);
                await process.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(30), token);
                Assert.Equal(0, process.ExitCode);
                var result = await output;
                Assert.False(string.IsNullOrWhiteSpace(result), "Edge exited without writing the DOM to stdout.");
                Assert.Contains("<title>passed</title>", result[..Math.Min(result.Length, 256)]);
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
        }
        finally
        {
            await DeleteProfileAsync(directory);
        }
    }

    private static async Task DeleteProfileAsync(DirectoryInfo directory)
    {
        // Edge helpers can briefly hold files open after the browser exits.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                directory.Delete(recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == 10 || ex is DirectoryNotFoundException)
                {
                    // Cleanup must not mask the DOM test result.
                    return;
                }

                await Task.Delay(100);
            }
        }
    }

    private static string TestPage()
    {
        var wide = new string('x', 240);
        string Format(string extension, string line, int count) =>
            DocumentPreviewHandler.Format(extension, string.Join('\n', Enumerable.Repeat(line, count))).Html;

        var first = Format(".cs", $"string s = \"{wide}\";", 120);
        var calls = new StringBuilder();
        void Add(string extension, string html)
        {
            calls.AppendLine($$"""
                await check("{{extension}}", "{{JsonEncodedText.Encode(html)}}", () => {{WebPreview.StageCode(html)}});
                """);
        }

        Add("JSON", Format(".json", $"{{\"value\":\"{wide}\"}}", 80));
        Add("XML", Format(".xml", $"<value>{wide}</value>", 140));
        Add("ASP", Format(".asp", $"<% ' {wide} %>", 100));
        Add("C#", first);

        return $$"""
            <!doctype html><title>running</title><script>
            const layout = () => new Promise(resolve => setTimeout(resolve, 50));
            async function check(name, html, stage) {
                const expected = new DOMParser().parseFromString('<!doctype html><body>' + html, 'text/html');
                const old = document.body.cloneNode(true);
                getSelection().selectAllChildren(document.body);
                scrollTo(200, 500);
                await layout();
                if (!scrollX || !scrollY || getSelection().isCollapsed) throw name + ' setup';
                if (!stage() || !document.documentElement.inert || !document.body.isEqualNode(old))
                    throw name + ' staging';
                const committed = {{WebPreview.CommitCode}};
                await layout();
                if (!committed || document.documentElement.inert || !document.body.isEqualNode(expected.body))
                    throw name + ' content';
                if (getSelection().rangeCount || scrollX || scrollY ||
                    getComputedStyle(document.documentElement).overflowAnchor !== 'none')
                    throw name + ' viewport';
            }
            window.onload = async () => {
                try {
                    {{calls}}
                    document.title = 'passed';
                } catch (error) { document.title = String(error); }
            };
            </script><body>{{first}}</body>
            """;
    }
}
