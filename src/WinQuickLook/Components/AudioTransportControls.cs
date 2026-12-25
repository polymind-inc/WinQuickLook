using Microsoft.UI.Xaml.Controls;

using WinRT;

namespace WinQuickLook.Components;

// Casting and aspect ratio only make sense for video.
internal sealed partial class AudioTransportControls : MediaTransportControls
{
    public AudioTransportControls()
    {
        ShowAndHideAutomatically = false;
        IsZoomButtonVisible = false;
    }

    [DynamicWindowsRuntimeCast(typeof(CommandBar))]
    [DynamicWindowsRuntimeCast(typeof(AppBarButton))]
    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        // The control resets the button's visibility, so take it out of the bar.
        if (GetTemplateChild("MediaControlsCommandBar") is CommandBar bar && GetTemplateChild("CastButton") is AppBarButton cast)
        {
            bar.PrimaryCommands.Remove(cast);
        }
    }
}
