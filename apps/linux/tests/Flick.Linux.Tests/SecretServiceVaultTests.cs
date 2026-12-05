using System.Text;
using Flick.Platform;

namespace Flick;

public sealed class SecretServiceVaultTests
{
    // Split so no single literal looks like a key to a secret scanner.
    private static readonly string FakeKey = "sk-" + "fake-0123456789abcdefXYZ";

    private static readonly SecretName Name = SecretName.Provider("openrouter", "openrouter.ai")!;

    [Fact]
    public void WithoutAKeyringNothingIsSavedAndTheStateSaysSo()
    {
        var service = new FakeService { Present = false };
        var meta = new FakeMeta();
        using var vault = new SecretServiceVault(service, meta);
        using var key = new SecretString(FakeKey);
        Assert.Equal(SecretSaveResult.NoKeyring, vault.Set(Name, key));
        Assert.Equal(KeyringState.NoKeyring, vault.State);
        Assert.Empty(service.Items);
        Assert.Empty(meta.Rows);
        Assert.Contains("keyring", KeyringText.NoKeyring, StringComparison.Ordinal);
    }

    [Fact]
    public void ADefaultCollectionThatIsMissingCountsAsNoKeyring()
    {
        using var vault = new SecretServiceVault(new FakeService { Collection = "/" }, null);
        using var key = new SecretString(FakeKey);
        Assert.Equal(SecretSaveResult.NoKeyring, vault.Set(Name, key));
    }

    [Fact]
    public void ALockedKeyringPromptsAndSavesNothing()
    {
        var service = new FakeService { Locked = true };
        var meta = new FakeMeta();
        using var vault = new SecretServiceVault(service, meta);
        using var key = new SecretString(FakeKey);
        Assert.Equal(SecretSaveResult.Locked, vault.Set(Name, key));
        Assert.Equal(KeyringState.Locked, vault.State);
        Assert.Equal(["/collection/default"], service.UnlockAsked);
        Assert.Empty(service.Items);
        Assert.Empty(meta.Rows);
    }

    [Fact]
    public async Task ASavedKeyIsTrimmedTaggedReadBackAndRedacted()
    {
        var service = new FakeService();
        var meta = new FakeMeta();
        using var vault = new SecretServiceVault(service, meta);
        using (var key = new SecretString("  " + FakeKey + " \t"))
        {
            Assert.Equal(SecretSaveResult.Saved, vault.Set(Name, key));
        }

        var (attributes, bytes) = Assert.Single(service.Items.Values);
        Assert.Equal("flick", attributes["application"]);
        Assert.Equal("provider.openrouter@openrouter.ai", attributes["name"]);
        Assert.Equal("openrouter.ai", attributes["host"]);
        Assert.Equal(FakeKey, Encoding.UTF8.GetString(bytes));
        Assert.All(service.Created, b => Assert.All(b, x => Assert.Equal(0, x)));

        using (var read = await vault.Read(Name, TestContext.Current.CancellationToken))
        {
            Assert.Equal(FakeKey, read?.Reveal());
        }

        Assert.Null(await vault.Read(SecretName.Provider("openrouter", "other.test")!, TestContext.Current.CancellationToken));
        Assert.DoesNotContain(FakeKey, Redactor.Global.Redact("sent " + FakeKey), StringComparison.Ordinal);
        var info = vault.Info(Name);
        Assert.True(info.Present);
        Assert.Equal(FakeKey[^4..], info.Last4);
        Assert.NotNull(info.AddedAt);
        Assert.NotNull(info.LastUsed);
        Assert.Single(vault.List());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("two\nlines")]
    public void AnEmptyOrMultiLineValueIsRefused(string text)
    {
        var service = new FakeService();
        using var vault = new SecretServiceVault(service, null);
        using var key = new SecretString(text);
        Assert.Equal(SecretSaveResult.InvalidValue, vault.Set(Name, key));
        Assert.Empty(service.Items);
    }

    [Fact]
    public void ChangingTheHostDeletesTheKey()
    {
        var service = new FakeService();
        var meta = new FakeMeta();
        using var vault = new SecretServiceVault(service, meta);
        using var key = new SecretString(FakeKey);
        vault.Set(Name, key);
        Assert.True(HostBinding.OnBaseUrlChange(vault, "openrouter", "https://openrouter.ai/api/v1", "openrouter.ai", "https://proxy.example.test/v1"));
        Assert.Empty(service.Items);
        Assert.Empty(meta.Rows);
        Assert.False(vault.Info(Name).Present);
    }

    [Fact]
    public void ALockedItemIsNotDeletedSilently()
    {
        var service = new FakeService();
        using var vault = new SecretServiceVault(service, null);
        using var key = new SecretString(FakeKey);
        vault.Set(Name, key);
        service.Locked = true;
        Assert.False(vault.Delete(Name));
        Assert.Equal(KeyringState.Locked, vault.State);
        Assert.Single(service.Items);
    }

    private sealed class FakeMeta : ISecretMeta
    {
        public Dictionary<string, SecretMetaRow> Rows { get; } = [];

        public void PutSecretMeta(SecretMetaRow row) => Rows[row.Name] = row;

        public void RemoveSecretMeta(string name) => Rows.Remove(name);

        public void TouchSecretMeta(string name, long lastUsed)
        {
            if (Rows.TryGetValue(name, out var row))
            {
                Rows[name] = row with { LastUsed = lastUsed };
            }
        }

        public IReadOnlyList<SecretMetaRow> ListSecretMeta() => [.. Rows.Values.OrderBy(r => r.Name, StringComparer.Ordinal)];
    }

    private sealed class FakeService : ISecretService
    {
        private int next;

        public bool Present { get; set; } = true;

        public bool Locked { get; set; }

        public string Collection { get; set; } = "/collection/default";

        public Dictionary<string, (Dictionary<string, string> Attributes, byte[] Secret)> Items { get; } = [];

        public List<byte[]> Created { get; } = [];

        public List<string> UnlockAsked { get; } = [];

        public bool IsAbsent => !Present;

        public string? OpenSession() => Present ? "/session/1" : null;

        public string? DefaultCollection() => Collection;

        public (string[] Unlocked, string[] Locked)? Search(IReadOnlyDictionary<string, string> attributes)
        {
            var found = Items.Where(i => attributes.All(a => i.Value.Attributes.TryGetValue(a.Key, out var v) && v == a.Value)).Select(i => i.Key).ToArray();
            string[] none = [];
            return Locked ? (none, found) : (found, none);
        }

        public byte[]? GetSecret(string item, string session) => Items.TryGetValue(item, out var found) ? found.Secret.ToArray() : null;

        public string? Create(string collection, string session, string label, IReadOnlyDictionary<string, string> attributes, byte[] secret)
        {
            if (Locked)
            {
                return "/prompt/1";
            }

            Created.Add(secret);
            foreach (var old in Items.Where(i => i.Value.Attributes["name"] == attributes["name"]).Select(i => i.Key).ToList())
            {
                Items.Remove(old);
            }

            Items[$"/item/{++next}"] = (new Dictionary<string, string>(attributes), secret.ToArray());
            return "/";
        }

        public string? Delete(string item)
        {
            if (Locked)
            {
                return "/prompt/2";
            }

            Items.Remove(item);
            return "/";
        }

        public bool Unlock(IReadOnlyList<string> objects)
        {
            UnlockAsked.AddRange(objects);
            return true;
        }
    }
}
