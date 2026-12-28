using System.Collections.Concurrent;

namespace NxtHUD.Services;

/// <summary>Runs calls into Windows' audio service one after another on a thread of its own.</summary>
/// <remarks>
/// The calls normally take a few milliseconds, but one has been seen to take 30 seconds while a
/// headset woke up. On the UI thread that would freeze the app, and with it the keyboard hook.
/// The volume keys have a worker to themselves, so that a slow mixer does not hold them up.
/// </remarks>
internal sealed class AudioWorker : IDisposable
{
    private readonly BlockingCollection<Action> _work = new();

    public AudioWorker()
    {
        var thread = new Thread(Work) { IsBackground = true, Name = "NxtHUD audio" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    /// <summary>Queues <paramref name="work"/>; the task ends with its result.</summary>
    public Task<T> Run<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Add(() =>
        {
            try
            {
                done.SetResult(work());
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        });
        return done.Task;
    }

    /// <summary>Queues <paramref name="work"/> without waiting for it.</summary>
    public void Post(Action work)
    {
        Add(() =>
        {
            try
            {
                work();
            }
            catch (Exception ex)
            {
                Log.Error("A call to the audio service failed unexpectedly.", ex);
            }
        });
    }

    /// <summary>Takes no more work. What is queued still runs, unless the app exits first.</summary>
    public void Dispose() => _work.CompleteAdding();

    private void Add(Action work)
    {
        if (!_work.IsAddingCompleted)
        {
            _work.Add(work);
        }
    }

    private void Work()
    {
        foreach (var work in _work.GetConsumingEnumerable())
        {
            work();
        }
    }
}
