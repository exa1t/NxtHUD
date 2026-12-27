using System.Windows.Threading;
using NxtHUD.Core.Media;

namespace NxtHUD.Services;

/// <summary>A restartable one-shot timer that fires on the UI thread.</summary>
internal sealed class DispatcherDelayTimer : IDelayTimer
{
    private readonly DispatcherTimer _timer;

    public DispatcherDelayTimer(Dispatcher dispatcher)
    {
        _timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher);
        _timer.Tick += OnTick;
    }

    public event EventHandler? Elapsed;

    public void Start(TimeSpan delay)
    {
        _timer.Stop();
        _timer.Interval = delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    private void OnTick(object? sender, EventArgs e)
    {
        _timer.Stop();
        Elapsed?.Invoke(this, EventArgs.Empty);
    }
}
