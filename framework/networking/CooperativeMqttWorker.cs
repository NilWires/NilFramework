using System;
using System.Threading;

namespace NilFramework.Networking;

// A finite scheduler actor, deliberately not a System.Threading.Thread shim.
// All methods belong to the scheduler owner; no concurrent execution is implied.
public sealed class CooperativeMqttWorker : IDisposable
{
    readonly Action step;
    readonly Func<bool> active;
    readonly Action<Exception> failed;
    Timer timer;
    bool running,
        executing;
    int generation;

    public CooperativeMqttWorker(Action step, Func<bool> active, Action<Exception> failed)
    {
        if (step == null)
            throw new ArgumentNullException(nameof(step));
        if (active == null)
            throw new ArgumentNullException(nameof(active));
        if (failed == null)
            throw new ArgumentNullException(nameof(failed));
        this.step = step;
        this.active = active;
        this.failed = failed;
    }

    public bool IsAlive => running;

    public void Start()
    {
        if (running)
            throw new InvalidOperationException("The MQTT actor is already scheduled.");
        int epoch = ++generation;
        running = true;
        try
        {
            timer = new Timer(Tick, epoch, 0, 10);
        }
        catch
        {
            running = false;
            throw;
        }
    }

    void Tick(object state)
    {
        int epoch = (int)state;
        if (!running || epoch != generation || executing)
            return;
        executing = true;
        try
        {
            if (!active())
            {
                Stop();
                return;
            }
            step();
        }
        catch (Exception error)
        {
            // Stop before notifying: the notification may reconnect and start a new actor.
            if (epoch == generation)
            {
                Stop();
                failed(error);
            }
        }
        finally
        {
            executing = false;
        }
    }

    public void Stop()
    {
        running = false;
        ++generation;
        var previous = timer;
        timer = null;
        previous?.Dispose();
    }

    public void Dispose()
    {
        Stop();
    }
}
