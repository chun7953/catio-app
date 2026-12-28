using System.Runtime.InteropServices;

namespace DiscordAudioStream;

/// <summary>
/// Adds or removes the button of a window from the taskbar. Unlike the other methods, this one doesn't change the style
/// of the window. Discord uses the style in order to choose which windows can be streamed.
/// </summary>
internal static class TaskbarButton
{
    private static ITaskbarList? taskbar;

    public static void SetVisible(IntPtr window, bool visible)
    {
        try
        {
            if (taskbar == null)
            {
                taskbar = (ITaskbarList)new TaskbarList();
                taskbar.HrInit();
            }
            if (visible)
            {
                taskbar.AddTab(window);
            }
            else
            {
                taskbar.DeleteTab(window);
            }
        }
        catch (COMException e)
        {
            // The taskbar may be restarting
            taskbar = null;
            Logger.Log("Failed to change the button of the taskbar: " + e.Message);
        }
    }

    [ComImport, Guid("56FDF344-FD6D-11D0-958A-006097C9A090")]
    private class TaskbarList
    {
    }

    [ComImport, Guid("56FDF342-FD6D-11D0-958A-006097C9A090"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList
    {
        void HrInit();
        void AddTab(IntPtr window);
        void DeleteTab(IntPtr window);
        void ActivateTab(IntPtr window);
        void SetActiveAlt(IntPtr window);
    }
}
