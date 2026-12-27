using System;
using System.Threading;
using System.Threading.Tasks;

using WinQuickLook.Preview;

namespace WinQuickLook.Tests;

internal static class TestCodeView
{
    public static CodeView Create(Func<string, string, CancellationToken, Task>? stage = null,
        Func<CancellationToken, Task>? reveal = null, Action? close = null, Action? hide = null,
        Func<bool>? processFailed = null) =>
        new(() => throw new NotSupportedException(), stage ?? ((_, _, _) => Task.CompletedTask), () =>
        {
            close?.Invoke();
            return ValueTask.CompletedTask;
        }, hide ?? (() => { }), processFailed ?? (() => false), reveal ?? (_ => Task.CompletedTask));
}
