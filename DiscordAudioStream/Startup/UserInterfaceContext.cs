using System.Threading;
using System.Windows.Forms;

namespace DiscordAudioStream;

/// <summary>
/// Continues the asynchronous methods in the UI thread. The one of Windows Forms throws an exception, which counts as a
/// crash, if something finishes while the program is ending.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "It is used until the program ends")]
internal sealed class UserInterfaceContext : SynchronizationContext
{
    private readonly WindowsFormsSynchronizationContext context = new();

    /// <summary>Must be called from the UI thread before creating any window.</summary>
    public static void Install()
    {
        WindowsFormsSynchronizationContext.AutoInstall = false;
        SetSynchronizationContext(new UserInterfaceContext());
    }

    public override void Post(SendOrPostCallback d, object? state)
    {
        try
        {
            context.Post(d, state);
        }
        catch (InvalidOperationException)
        {
            Logger.Log("The program is being closed, nothing else is done in the UI thread");
        }
    }

    public override void Send(SendOrPostCallback d, object? state)
    {
        context.Send(d, state);
    }

    public override SynchronizationContext CreateCopy()
    {
        return this;
    }
}
