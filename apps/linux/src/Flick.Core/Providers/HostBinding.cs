using System.Net;

namespace Flick;

/// <summary>
/// Host binding (ADR-011 rule 6, <c>crates/providers/src/http.rs</c>): a key goes only to the host it was entered for, only over https
/// (plain http only to this machine: <c>localhost</c>, <c>127.0.0.0/8</c>, <c>::1</c>), and changing a provider's host deletes its key.
/// </summary>
internal static class HostBinding
{
    /// <summary>True when <paramref name="url"/> names this machine.</summary>
    public static bool IsLoopback(Uri url)
    {
        var host = url.Host.Trim('[', ']');
        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip));
    }

    /// <summary>Allows only <paramref name="boundHost"/>, over https (http only for loopback); throws <see cref="ProviderException"/> otherwise.</summary>
    public static void Check(Uri url, string boundHost)
    {
        var host = url.Host.Trim('[', ']');
        if (!string.Equals(host, boundHost, StringComparison.OrdinalIgnoreCase))
        {
            throw ProviderException.HostMismatch(boundHost, host);
        }

        if (url.Scheme != Uri.UriSchemeHttps && !(url.Scheme == Uri.UriSchemeHttp && IsLoopback(url)))
        {
            throw ProviderException.InsecureUrl(host);
        }
    }

    /// <summary>
    /// Call when provider <paramref name="id"/>'s base URL changes from <paramref name="oldBaseUrl"/> to <paramref name="newBaseUrl"/>. When
    /// the host changed and a key was bound to <paramref name="oldKeyHost"/>, that key is deleted. True when the user must enter a key again.
    /// </summary>
    public static bool OnBaseUrlChange(ISecretVault vault, string id, string oldBaseUrl, string? oldKeyHost, string newBaseUrl)
    {
        if (string.Equals(HostOf(oldBaseUrl), HostOf(newBaseUrl), StringComparison.OrdinalIgnoreCase) || oldKeyHost is null)
        {
            return false;
        }

        if (SecretName.Provider(id, oldKeyHost) is { } name)
        {
            vault.Delete(name);
        }

        return true;
    }

    private static string? HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : null;
}
