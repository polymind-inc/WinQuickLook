using System;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;

using Windows.System;

namespace WinQuickLook.Components;

internal static class PreviewShortcuts
{
    public static string ToolTip(string key) => Strings.Get(key) + (key switch
    {
        "ZoomIn" => " (Ctrl + +)",
        "ZoomOut" => " (Ctrl + -)",
        "Fit" => " (Ctrl + 0)",
        "PreviousPage" => " (Page Up)",
        "NextPage" => " (Page Down)",
        "FullScreen" => " (F11)",
        _ => ""
    });

    public static void AddZoom(UIElement view, Action zoomIn, Action zoomOut, Action fit)
    {
        const VirtualKeyModifiers control = VirtualKeyModifiers.Control;
        Add(view, VirtualKey.Add, zoomIn, control);
        Add(view, (VirtualKey)0xBB, zoomIn, control); // OEM plus
        Add(view, (VirtualKey)0xBB, zoomIn, control | VirtualKeyModifiers.Shift);
        Add(view, VirtualKey.Subtract, zoomOut, control);
        Add(view, (VirtualKey)0xBD, zoomOut, control); // OEM minus
        Add(view, VirtualKey.Number0, fit, control);
        Add(view, VirtualKey.NumberPad0, fit, control);
    }

    public static void Add(UIElement view, VirtualKey key, Action action, VirtualKeyModifiers modifiers = VirtualKeyModifiers.None)
    {
        view.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        accelerator.Invoked += (_, args) =>
        {
            args.Handled = true;
            action();
        };
        view.KeyboardAccelerators.Add(accelerator);
    }
}
