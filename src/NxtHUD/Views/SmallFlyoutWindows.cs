using NxtHUD.Core.Flyouts;
using NxtHUD.Core.ViewModels;

namespace NxtHUD.Views;

/// <summary>The volume flyout: the system volume and, when opened, the volume of each app.</summary>
public partial class VolumeFlyoutWindow : FlyoutWindowBase
{
    private const double CardWidth = 320;

    /// <summary>The apps are read once for every this many ticks: they change rarely and cost more to read.</summary>
    private const int TicksPerMixerRefresh = 5;

    private readonly VolumeFlyoutViewModel _viewModel;
    private int _ticks;

    public VolumeFlyoutWindow(VolumeFlyoutViewModel viewModel, FlyoutWindowContext context)
    {
        _viewModel = viewModel;

        Configure(viewModel, context, CardWidth, settings => FlyoutPlacement.Split(settings.VolumePosition));
        InitializeComponent();
        BuildChrome();
    }

    /// <summary>
    /// Re-reads the volume ten times a second while visible, so the bar follows a held key
    /// and changes made elsewhere (the taskbar slider, another app).
    /// </summary>
    protected override TimeSpan? TickInterval => TimeSpan.FromMilliseconds(100);

    protected override void OnTick()
    {
        _viewModel.Refresh();
        if (++_ticks % TicksPerMixerRefresh == 0)
        {
            _viewModel.RefreshMixer();
        }
    }
}

/// <summary>The microphone flyout: whether it is muted. It appears where the lock keys flyout does.</summary>
public partial class MicrophoneFlyoutWindow : FlyoutWindowBase
{
    private const double CardWidth = 240;

    public MicrophoneFlyoutWindow(MicrophoneFlyoutViewModel viewModel, FlyoutWindowContext context)
    {
        Configure(viewModel, context, CardWidth, settings => FlyoutPlacement.Split(settings.LockKeysPosition));
        InitializeComponent();
        BuildChrome();
    }
}

/// <summary>The sound output flyout: the device the shortcut switched to. It appears where the lock keys flyout does.</summary>
public partial class OutputFlyoutWindow : FlyoutWindowBase
{
    private const double CardWidth = 340;

    public OutputFlyoutWindow(OutputFlyoutViewModel viewModel, FlyoutWindowContext context)
    {
        Configure(viewModel, context, CardWidth, settings => FlyoutPlacement.Split(settings.LockKeysPosition));
        InitializeComponent();
        BuildChrome();
    }
}

/// <summary>The lock keys flyout: which of Caps/Num/Scroll Lock was toggled, and its new state.</summary>
public partial class LockKeysFlyoutWindow : FlyoutWindowBase
{
    private const double CardWidth = 240;

    public LockKeysFlyoutWindow(LockKeysFlyoutViewModel viewModel, FlyoutWindowContext context)
    {
        Configure(viewModel, context, CardWidth, settings => FlyoutPlacement.Split(settings.LockKeysPosition));
        InitializeComponent();
        BuildChrome();
    }
}

/// <summary>
/// The low battery warning for the mouse and Bluetooth devices. It has no position setting of its
/// own and appears where the lock keys flyout does.
/// </summary>
public partial class MouseBatteryFlyoutWindow : FlyoutWindowBase
{
    private const double CardWidth = 320;

    public MouseBatteryFlyoutWindow(MouseBatteryFlyoutViewModel viewModel, FlyoutWindowContext context)
    {
        Configure(viewModel, context, CardWidth, settings => FlyoutPlacement.Split(settings.LockKeysPosition));
        InitializeComponent();
        BuildChrome();
    }
}

/// <summary>The "Up Next" flyout: a brief announcement of the track that just started.</summary>
public partial class UpNextFlyoutWindow : FlyoutWindowBase
{
    private const double CardWidth = 300;

    public UpNextFlyoutWindow(UpNextFlyoutViewModel viewModel, FlyoutWindowContext context)
    {
        Configure(viewModel, context, CardWidth, settings => FlyoutPlacement.Split(settings.UpNextPosition));
        InitializeComponent();
        BuildChrome();
    }
}
