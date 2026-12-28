using System.Windows.Forms;

namespace DiscordAudioStream;

public static class InvokeOnUI
{
    private static readonly Control mainForm = Application.OpenForms[0];

    // The other threads may still be working while the program is being closed
    private static bool IsClosed => mainForm.IsDisposed || !mainForm.IsHandleCreated;

    /// <exception cref="ObjectDisposedException">The program is being closed.</exception>
    public static T RunSync<T>(Func<T> func)
    {
        try
        {
            return (T)mainForm.Invoke(func);
        }
        catch (InvalidOperationException e) when (e is not ObjectDisposedException && IsClosed)
        {
            throw new ObjectDisposedException(mainForm.Name, e);
        }
    }

    /// <summary>Does nothing if the program is being closed.</summary>
    public static void RunAsync(Action action)
    {
        try
        {
            _ = mainForm.BeginInvoke(action);
        }
        catch (InvalidOperationException) when (IsClosed)
        {
            Logger.Log("The program is being closed, ignoring the last actions");
        }
    }

    public static bool FocusMainForm()
    {
        return mainForm.Focus();
    }
}
