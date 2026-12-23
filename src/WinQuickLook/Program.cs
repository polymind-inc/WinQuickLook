using System.Threading;

using Microsoft.UI.Reactor;

namespace WinQuickLook;

internal static class Program
{
    public static void Main()
    {
        using var instance = new Mutex(false, @"Local\WinQuickLook", out var created);

        if (!created)
        {
            return;
        }

        using var app = new App();
        ReactorApp.Run(_ => app.Start());
    }
}
