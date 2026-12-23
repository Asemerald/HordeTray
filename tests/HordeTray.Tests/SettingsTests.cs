using HordeTray.Settings;

namespace HordeTray.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("hordetray-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Template_is_valid_and_not_configured()
    {
        AppSettings settings = AppSettings.Parse(AppSettings.Template);

        Assert.False(settings.IsConfigured);
        Assert.Equal(new AppSettings().ActivePollSeconds, settings.ActivePollSeconds);
        Assert.Equal(new AppSettings().NotifyOn, settings.NotifyOn);
    }

    [Fact]
    public void Reads_server_and_streams()
    {
        AppSettings settings = AppSettings.Parse("""{ "serverUrl": "http://horde:5000", "streams": [" main ", "main", ""] }""");

        Assert.Equal("http://horde:5000/", settings.Server!.AbsoluteUri);
        Assert.Equal(["main"], settings.Streams);
        Assert.True(settings.IsConfigured);
    }

    [Theory]
    [InlineData("""{ "stream": ["main"] }""", "stream")]
    [InlineData("""{ "streams": null }""", "streams")]
    [InlineData("""{ "streams": "main" }""", "streams")]
    [InlineData("""{ "serverUrl": "horde:5000" }""", "serverUrl")]
    [InlineData("""{ "serverUrl": "file:///c:/windows" }""", "serverUrl")]
    [InlineData("""{ "serverUrl": "http://user:secret@horde" }""", "serverUrl")]
    [InlineData("""{ "serverUrl": "http://horde/?a=b" }""", "serverUrl")]
    [InlineData("""{ "activePollSeconds": 0 }""", "activePollSeconds")]
    [InlineData("""{ "maxJobsPerStream": 5000 }""", "maxJobsPerStream")]
    [InlineData("""{ "notifyOn": ["fail"] }""", "notifyOn")]
    [InlineData("{", "line 1")]
    [InlineData("", "line 1")]
    public void Explains_what_is_wrong(string json, string mention)
    {
        SettingsException error = Assert.Throws<SettingsException>(() => AppSettings.Parse(json));

        Assert.Contains(mention, error.Message);
        Assert.DoesNotContain("secret", error.Message);
    }

    [Theory]
    [InlineData("", "", true)]
    [InlineData("nightly*", "", true)]
    [InlineData("*cook*", "", true)]
    [InlineData("nightly-cook", "", true)]
    [InlineData("Release*", "", false)]
    [InlineData("nightly*", "*cook", false)]
    public void Filters_jobs_by_name_or_template(string include, string exclude, bool expected)
    {
        AppSettings settings = new()
        {
            Jobs = include.Length > 0 ? [include] : [],
            ExcludeJobs = exclude.Length > 0 ? [exclude] : [],
        };

        Assert.Equal(expected, settings.MatchesJob("Nightly Cook", "nightly-cook"));
    }

    [Fact]
    public void Filters_users_by_any_identity()
    {
        AppSettings settings = new() { StartedBy = ["ada.l"] };

        Assert.True(settings.MatchesUser("Ada Lovelace", "ADA.L", null));
        Assert.False(settings.MatchesUser("Alan Turing", null));
        Assert.True(new AppSettings().MatchesUser(null, null));
    }

    [Fact]
    public void Store_creates_the_template_once_and_detects_edits()
    {
        SettingsStore store = new(Path.Combine(_folder, "sub", "settings.json"));

        Assert.True(store.EnsureExists());
        Assert.False(store.EnsureExists());
        store.Load();
        Assert.False(store.HasChanged());

        File.WriteAllText(store.FilePath, """{ "streams": ["main"] }""");
        File.SetLastWriteTimeUtc(store.FilePath, DateTime.UtcNow.AddMinutes(1));

        Assert.True(store.HasChanged());
        Assert.Equal(["main"], store.Load().Streams);
        Assert.False(store.HasChanged());
    }

    [Fact]
    public void Store_does_not_retry_an_invalid_file_until_it_changes()
    {
        SettingsStore store = new(Path.Combine(_folder, "settings.json"));
        File.WriteAllText(store.FilePath, "{");

        Assert.Throws<SettingsException>(store.Load);
        Assert.False(store.HasChanged());
    }

    [Fact]
    public void Token_is_encrypted_and_only_readable_for_its_server()
    {
        string path = Path.Combine(_folder, "token.dat");
        TokenStore store = new(path);
        Uri server = new("https://horde.example.com/");

        store.Save(server, "  Bearer abc.def.ghi ");

        Assert.Equal("abc.def.ghi", store.Load(server));
        Assert.Null(store.Load(new Uri("https://evil.example.com/")));
        Assert.Null(store.Load(new Uri("http://horde.example.com/")));
        Assert.DoesNotContain("abc.def.ghi", File.ReadAllText(path));

        store.Clear();
        Assert.Null(store.Load(server));
    }

    [Fact]
    public void Damaged_token_file_means_no_token()
    {
        string path = Path.Combine(_folder, "token.dat");
        File.WriteAllText(path, "garbage");

        Assert.Null(new TokenStore(path).Load(new Uri("https://horde.example.com/")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("two words")]
    [InlineData("line\r\nbreak")]
    public void Rejects_text_that_cannot_be_a_token(string token) =>
        Assert.Throws<FormatException>(() => TokenStore.Normalize(token));

    [Fact]
    public void Startup_entry_can_be_turned_on_and_off()
    {
        const string key = @"Software\HordeTray.Tests";
        try
        {
            StartupRegistration startup = new("\"C:\\Apps\\HordeTray.exe\"", key);
            Assert.False(startup.IsEnabled);
            startup.IsEnabled = true;
            Assert.True(startup.IsEnabled);
            startup.IsEnabled = false;
            Assert.False(startup.IsEnabled);
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
        }
    }
}
