using System.Drawing;
using System.Windows.Forms;

using DiscordAudioStream.VideoCapture.CaptureStrategy;

namespace DiscordAudioStream;

/// <summary>Lets the user choose the mascot in the general edition, and keeps the icon of the program up to date in both.</summary>
internal sealed class CompanionSelector : IDisposable
{
    private const int ICON_SIZE = 64;

    private readonly Func<Task> beforeChange;
    private readonly Action afterChange;
    private readonly Action<Icon> setIcon;
    private readonly Icon catIcon;
    private readonly ContextMenuStrip picker = new();
    private readonly MenuCloser pickerCloser;
    private Icon? houseIcon;

    /// <param name="beforeChange">Called while the previous mascot is still selected.</param>
    /// <param name="afterChange">Called when another one is selected.</param>
    /// <param name="setIcon">Called with the new icon of the program.</param>
    /// <param name="catIcon">The one to use while the usual mascot is running.</param>
    public CompanionSelector(Func<Task> beforeChange, Action afterChange, Action<Icon> setIcon, Icon catIcon)
    {
        this.beforeChange = beforeChange;
        this.afterChange = afterChange;
        this.setIcon = setIcon;
        this.catIcon = catIcon;
        pickerCloser = new(picker);
        AudioNotes.Click += (sender, e) => CompanionNotes.ShowAudio(houseIcon ?? catIcon);
    }

    /// <summary>Submenu with the list of programs.</summary>
    public ToolStripMenuItem Menu { get; } = new() { Visible = Edition.IsGeneral };

    /// <summary>For the audio menu.</summary>
    public ToolStripMenuItem AudioNotes { get; } = new();

    public static void ShowScreenshotsHelp(Icon icon)
    {
        CompanionNotes.ShowScreenshots(icon);
    }

    public void Dispose()
    {
        AudioNotes.Dispose();
        pickerCloser.Dispose();
        picker.Dispose();
        Menu.Dispose();
        CompanionImage.Set(null);
        DestroyHouseIcon();
    }

    public void RefreshTexts()
    {
        string name = Companion.IsSelected ? ResidentMode.GetShortTitle(Companion.Name) : Language.Pick("none", "なし");
        AudioNotes.Text = CompanionNotes.AudioTitle;
        Menu.Text = Language.Pick("Mascot: ", "マスコット: ") + name;
    }

    public void RefreshList(IReadOnlyList<CompanionList.Program> programs)
    {
        if (Edition.IsGeneral)
        {
            ResidentMode.ClearItems(Menu);
            CompanionMenu.AddItems(Menu.DropDownItems, programs, program => _ = SelectAndCheck(program));
        }
    }

    /// <summary>Displays the list of programs next to the cursor.</summary>
    public async void ShowPicker()
    {
        IReadOnlyList<CompanionList.Program> programs;
        try
        {
            programs = await ThreadLoads.RunInBackground("Mascot list", CompanionList.Find).ConfigureAwait(true);
        }
        catch (Exception e)
        {
            Logger.Log("Failed to list the programs:");
            Logger.Log(e);
            return;
        }
        if (picker.IsDisposed || picker.Visible)
        {
            return;
        }
        while (picker.Items.Count > 0)
        {
            picker.Items[0].Dispose();
        }
        CompanionMenu.AddItems(picker.Items, programs, program => _ = Select(program));
        picker.Show(Cursor.Position);
    }

    /// <summary>Reads the icon of the mascot again.</summary>
    public async Task LoadIcon()
    {
        if (!Edition.IsGeneral)
        {
            SetHouseIcon();
            return;
        }
        string file = Companion.File;
        Bitmap? image = await ThreadLoads.RunInBackground("Mascot icon", CompanionImage.Load).ConfigureAwait(true);
        if (picker.IsDisposed || file != Companion.File)
        {
            // The user has already selected another one
            image?.Dispose();
            return;
        }
        CompanionImage.Set(image);
        SetHouseIcon();
    }

    /// <summary>Only for the edition of the usual mascot.</summary>
    public void SetCatConnected(bool connected)
    {
        if (Edition.IsGeneral || connected == HousePicture.IsCatConnected)
        {
            return;
        }
        HousePicture.IsCatConnected = connected;
        if (!connected)
        {
            SetHouseIcon();
            return;
        }
        setIcon(catIcon);
        DestroyHouseIcon();
        houseIcon = null;
    }

    private void SetHouseIcon()
    {
        using Bitmap picture = HousePicture.Create(ICON_SIZE, streaming: true);
        Icon newIcon = Icon.FromHandle(picture.GetHicon());
        setIcon(newIcon);
        DestroyHouseIcon();
        houseIcon = newIcon;
    }

    private void DestroyHouseIcon()
    {
        if (houseIcon != null)
        {
            // Icon.FromHandle doesn't own the handle
            _ = Windows.Win32.PInvoke.DestroyIcon((Windows.Win32.UI.WindowsAndMessaging.HICON)houseIcon.Handle);
            houseIcon.Dispose();
        }
    }

    // The guide has its own check
    private async Task SelectAndCheck(CompanionList.Program? program)
    {
        await Select(program).ConfigureAwait(true);
        if (program == null)
        {
            return;
        }
        bool? excluded = await ThreadLoads.RunInBackground("Mascot check", CatOverlay.CheckExclusion).ConfigureAwait(true);
        if (excluded == true && !picker.IsDisposed)
        {
            ShowScreenshotsHelp(houseIcon ?? catIcon);
        }
    }

    private async Task Select(CompanionList.Program? program)
    {
        string file = program?.File ?? "";
        if (file.Equals(Companion.File, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        await beforeChange().ConfigureAwait(true);
        Companion.Select(file, program?.Name ?? "");
        afterChange();
        await LoadIcon().ConfigureAwait(true);
    }
}
