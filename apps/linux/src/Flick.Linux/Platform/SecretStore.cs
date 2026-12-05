namespace Flick.Platform;

/// <summary>
/// Reads capture secrets (the webhook URL, the Notion token) from the desktop keyring through the Secret Service, using <c>secret-tool</c>
/// (libsecret). A secret is stored with the attributes <c>service flick</c>, <c>id</c> and <c>host</c>: asking for another host finds nothing,
/// which is the host binding of ADR-011. Read only: the value is never passed in an argument and never logged.
/// </summary>
internal sealed class SecretStore : ISecretStore
{
    /// <inheritdoc />
    public Task<string?> Get(string id, string host, CancellationToken cancellationToken) => Task.Run(
        () =>
        {
            var result = Exec.Run("secret-tool", ["lookup", "service", "flick", "id", id, "host", host]);
            return result is { ExitCode: 0 } && result.Output.Length > 0 ? result.Output.TrimEnd('\n') : null;
        },
        cancellationToken);
}
