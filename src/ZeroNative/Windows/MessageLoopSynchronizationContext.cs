#if ZERO_NATIVE_HAS_WEBVIEW2
using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Runtime.Versioning;
using System.Threading;

namespace ZeroNative.Windows;

/// <summary>
/// Marshals awaited continuations back onto the Win32 message-loop (STA) thread.
///
/// WebView2's <c>CoreWebView2Environment</c>, controller, and <c>CoreWebView2</c>
/// are single-threaded-apartment COM objects: they must be created and used on
/// the one thread that owns the host window and pumps its messages. Without a
/// synchronization context, awaits resume on the thread pool (MTA), which makes
/// the WebView2 objects throw <c>RPC_E_WRONG_THREAD</c>. Installing this context
/// on the UI thread keeps every continuation on that thread instead.
///
/// <see cref="Post"/> enqueues the work and wakes the loop with a message; the
/// loop calls <see cref="Drain"/> after each message to run it.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class MessageLoopSynchronizationContext : SynchronizationContext
{
    private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _queue = new();
    private readonly IntPtr _hwnd;
    private readonly int _threadId;

    public MessageLoopSynchronizationContext(IntPtr hwnd)
    {
        _hwnd = hwnd;
        _threadId = Environment.CurrentManagedThreadId;
    }

    public override void Post(SendOrPostCallback d, object? state)
    {
        _queue.Enqueue((d, state));
        Win32.WakeMessageLoop(_hwnd);
    }

    public override void Send(SendOrPostCallback d, object? state)
    {
        // Already on the loop thread: run inline so STA COM access stays on-thread.
        if (Environment.CurrentManagedThreadId == _threadId)
        {
            d(state);
            return;
        }

        // Otherwise queue it and block the caller until the loop runs it.
        using var done = new ManualResetEventSlim(false);
        ExceptionDispatchInfo? error = null;
        Post(_ =>
        {
            try { d(state); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
            finally { done.Set(); }
        }, null);
        done.Wait();
        error?.Throw();
    }

    /// <summary>Runs every queued continuation. Invoked from the message loop.</summary>
    public void Drain()
    {
        while (_queue.TryDequeue(out var work))
            work.Callback(work.State);
    }
}
#endif
