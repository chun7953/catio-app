using System.Drawing;
using System.Windows.Forms;

using CustomComponents;

namespace DiscordAudioStream;

internal partial class AboutForm : Form
{
    public AboutForm(bool darkMode)
    {
        Logger.EmptyLine();
        Logger.Log("Initializing AboutForm. darkMode = " + darkMode);

        if (darkMode)
        {
            HandleCreated += DarkThemeManager.FormHandleCreated;
        }

        InitializeComponent();
        if (HousePicture.IsUsed)
        {
            logoPictureBox.Image = HousePicture.Create(logoPictureBox.Width, streaming: true);
        }

        if (Edition.IsGeneral)
        {
            descriptionLabel.Text = "Shows your mascot in game streams.";
        }
        if (Language.IsJapanese)
        {
            Text = "ライセンスと作者";
            descriptionLabel.Text = (Edition.IsGeneral ? "マスコット" : Companion.Name) + "をゲーム配信に映します。非公式のアプリです。";
            infoGroup.Text = "情報";
            updatesLink.Text = "公開した版の一覧";
            licenseLabel.Text = "ライセンス: GPL-3.0";
            pagesGroup.Text = "リンク";
            projectLink.Text = "Catioのページ";
            issuesLink.Text = "不具合報告";
            licenseLink.Text = "ライセンス";
        }
        versionLabel.Text = $"Build {Updater.CurrentBuild?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?"} ({BuildInfo.Bitness})";

        ApplyDarkTheme(darkMode);
    }

    private void ApplyDarkTheme(bool darkMode)
    {
        if (darkMode)
        {
            BackColor = DarkThemeManager.DarkBackColor;
            ForeColor = Color.White;
        }

        updatesLink.LinkColor = DarkThemeManager.AccentColor;
        screenRecorderLink.LinkColor = DarkThemeManager.AccentColor;
        moduleArtLabel.LinkColor = DarkThemeManager.AccentColor;
        projectLink.LinkColor = DarkThemeManager.AccentColor;
        licenseLink.LinkColor = DarkThemeManager.AccentColor;
        issuesLink.LinkColor = DarkThemeManager.AccentColor;
        authorLink.LinkColor = DarkThemeManager.AccentColor;

        infoGroup.SetDarkMode(darkMode);
        pagesGroup.SetDarkMode(darkMode);
    }

    // Events

    private void projectLink_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
    {
        WebPage.Open(Properties.Resources.URL_ProjectLink);
    }

    private void issuesLink_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
    {
        WebPage.Open(Properties.Resources.URL_IssuesLink);
    }

    private void updatesLink_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
    {
        WebPage.Open(Properties.Resources.URL_UpdatesLink);
    }

    private void AboutForm_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            Close();
        }
    }

    private void licenseLink_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
    {
        WebPage.Open(Properties.Resources.URL_LicenseLink);
    }

    private void moduleArtLabel_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
    {
        WebPage.Open(Properties.Resources.URL_ModuleArtLink);
    }

    private void screenRecorderLink_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
    {
        WebPage.Open(Properties.Resources.URL_ScreenRecorderLink);
    }

    private void authorLink_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
    {
        WebPage.Open(Properties.Resources.URL_AuthorLink);
    }
}
