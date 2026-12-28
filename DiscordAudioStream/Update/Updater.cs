using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

using DiscordAudioStream.Properties;

// Required for dotnet format
using HttpClient = System.Net.Http.HttpClient;

namespace DiscordAudioStream;

/// <summary>
/// Downloads new builds of Catio from GitHub and replaces the current program.
/// Everyone gets the public releases. A computer that has a token gets the test builds instead.
/// </summary>
internal static class Updater
{
    // Files of the latest release, see .github/workflows/release.yml
    private const string RELEASE_FILE_URL = "https://github.com/chun7953/catio-app/releases/latest/download/{0}";
    // Test builds. This branch only contains the program, see tools/publish.sh
    private const string TEST_FILE_URL = "https://api.github.com/repos/chun7953/catio-app/contents/{0}?ref=updates";
    private const string INFORMATION_FILE = "latest.json";
    private const string PROGRAM_FILE = "Catio.zip";
    private const string OLD_SUFFIX = ".old";
    private const int RESTORE_ATTEMPTS = 20;
    private const int RESTORE_INTERVAL_MS = 500;
    // Only used by the automatic tests
    private const string TOKEN_VARIABLE = "CATIO_UPDATE_TOKEN";

    public sealed record Build(int Number, string Sha256);

    // Contents of latest.json, see tools/publish.sh. This reader is part of Windows, others would make the program larger
    [DataContract]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "The reader creates it")]
    private sealed class Information
    {
        [DataMember(Name = "build", IsRequired = true)]
        public int Build { get; set; }

        [DataMember(Name = "sha256", IsRequired = true)]
        public string Sha256 { get; set; } = "";
    }

    public static int? CurrentBuild { get; set; } = ParseNumber(BuildInfo.BUILD_ID);

    /// <summary>Build that will be used after restarting.</summary>
    public static int AppliedBuild { get; private set; }

    public static bool HasToken => LoadToken().Length > 0;

    /// <summary>From now on, use the public releases.</summary>
    public static void ForgetToken()
    {
        Settings.Default.UpdateToken = "";
    }

    // It was saved by an older version, and can only be read by the current Windows user
    private static string LoadToken()
    {
        try
        {
            string stored = Settings.Default.UpdateToken;
            return stored.Length == 0
                ? Environment.GetEnvironmentVariable(TOKEN_VARIABLE) ?? ""
                : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            Logger.Log("Cannot read the update token: " + e.Message);
            return "";
        }
    }

    /// <exception cref="HttpRequestException">GitHub is not available, or the token is not valid.</exception>
    public static async Task<Build> GetLatestBuild()
    {
        using HttpResponseMessage response = await GetFile(INFORMATION_FILE).ConfigureAwait(false);
        return ReadBuild(await response.Content.ReadAsStreamAsync().ConfigureAwait(false));
    }

    internal static Build ReadBuild(Stream json)
    {
        Information information = (Information)new DataContractJsonSerializer(typeof(Information)).ReadObject(json);
        return new(information.Build, information.Sha256);
    }

    public static async Task<byte[]> Download(Build build)
    {
        using HttpResponseMessage response = await GetFile(PROGRAM_FILE).ConfigureAwait(false);
        byte[] zip = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);

        using SHA256 sha256 = SHA256.Create();
        string hash = BitConverter.ToString(sha256.ComputeHash(zip)).Replace("-", "");
        if (!hash.Equals(build.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The downloaded file is corrupted");
        }
        return zip;
    }

    /// <summary>Replaces the files of the program. The new version is used after restarting.</summary>
    public static void Apply(Build build, byte[] zip, string programPath)
    {
        using ZipArchive archive = new(new MemoryStream(zip), ZipArchiveMode.Read);
        // The older versions also need Catio.exe.config in the file, or they can't update. See SettingsFile
        ReplaceFile(archive, "Catio.exe", programPath);
        AppliedBuild = build.Number;
    }

    // A program that is running cannot be overwritten, but it can be renamed
    private static void ReplaceFile(ZipArchive archive, string name, string destination)
    {
        ZipArchiveEntry entry = archive.Entries.First(e => e.Name == name);
        string newFile = destination + ".new";
        string oldFile = destination + OLD_SUFFIX;
        using (Stream input = entry.Open())
        using (FileStream output = File.Create(newFile))
        {
            input.CopyTo(output);
        }

        bool replaces = File.Exists(destination);
        if (replaces)
        {
            File.Delete(oldFile);
            File.Move(destination, oldFile);
        }
        try
        {
            File.Move(newFile, destination);
        }
        catch when (replaces)
        {
            File.Move(oldFile, destination);
            throw;
        }
    }

    /// <summary>Undoes Apply. The new version must not be running.</summary>
    public static void RestoreOldFiles(string programPath)
    {
        foreach (string file in new[] { programPath + ".config", programPath })
        {
            RestoreOldFile(file);
        }
    }

    // An antivirus may be reading the new file, or Windows may need some time after closing the program
    private static void RestoreOldFile(string file)
    {
        for (int attempt = 1; File.Exists(file + OLD_SUFFIX); attempt++)
        {
            try
            {
                File.Delete(file);
                File.Move(file + OLD_SUFFIX, file);
            }
            catch (Exception e) when (attempt < RESTORE_ATTEMPTS && e is IOException or UnauthorizedAccessException)
            {
                Logger.Log("Cannot restore the old version yet: " + e.Message);
                Thread.Sleep(RESTORE_INTERVAL_MS);
            }
        }
    }

    public static void DeleteOldFiles(string programPath)
    {
        foreach (string file in new[] { programPath + OLD_SUFFIX, programPath + ".config" + OLD_SUFFIX })
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Logger.Log("Old version is still in use, it will be deleted later: " + file);
            }
        }
        // The tests change it
        if (CurrentBuild != null)
        {
            SettingsFile.DeleteProgramConfig(programPath);
        }
    }

    private static Task<HttpResponseMessage> GetFile(string name)
    {
        string token = LoadToken();
        return token.Length == 0
            ? GetReleaseFile(new Uri(string.Format(CultureInfo.InvariantCulture, RELEASE_FILE_URL, name)))
            : GetTestFile(new Uri(string.Format(CultureInfo.InvariantCulture, TEST_FILE_URL, name)), "application/vnd.github.raw+json", token);
    }

    private static async Task<HttpResponseMessage> GetReleaseFile(Uri url)
    {
        using HttpClientHandler handler = new() { CheckCertificateRevocationList = true };
        using HttpClient client = new(handler);
        client.DefaultRequestHeaders.UserAgent.ParseAdd(BuildInfo.APP_NAME);
        return (await client.GetAsync(url).ConfigureAwait(false)).EnsureSuccessStatusCode();
    }

    private static async Task<HttpResponseMessage> GetTestFile(Uri url, string accept, string token)
    {
        // Files are stored in another server. Follow the redirection manually, the token must only be sent to GitHub
        using HttpClientHandler handler = new() { AllowAutoRedirect = false, CheckCertificateRevocationList = true };
        using HttpClient client = new(handler);
        client.DefaultRequestHeaders.UserAgent.ParseAdd(BuildInfo.APP_NAME);

        using HttpRequestMessage request = new(HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd(accept);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        HttpResponseMessage response = await client.SendAsync(request).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Redirect && response.Headers.Location != null)
        {
            Uri location = new(url, response.Headers.Location);
            response.Dispose();
            response = await client.GetAsync(location).ConfigureAwait(false);
        }
        return response.EnsureSuccessStatusCode();
    }

    private static int? ParseNumber(string text)
    {
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : null;
    }
}
