namespace Rtsp.AuthenticationUtils;

using System;
using System.Linq;
using System.Net;

public class ServerAuthenticationDigestSimple : ServerAuthenticationDigest
{
    public ServerAuthenticationDigestSimple(
        NetworkCredential credentials,
        string realm,
        HashAlgorithm algorithm = HashAlgorithm.MD5,
        QopMode qop = QopMode.Auth,
        TimeSpan? nonceLifetime = null)
        : this(credentials, realm, algorithm, qop, nonceLifetime, utcNow: null)
    {
    }

    internal ServerAuthenticationDigestSimple(
        NetworkCredential credentials,
        string realm,
        HashAlgorithm algorithm,
        QopMode qop,
        TimeSpan? nonceLifetime,
        Func<DateTimeOffset>? utcNow)
        : base(username => GetPassword(credentials, username), realm, algorithm, qop, nonceLifetime, utcNow)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        ArgumentException.ThrowIfNullOrWhiteSpace(realm);

        try
        {
            ValidateUserAndPassword(credentials.UserName, credentials.Password);
        }
        catch (Exception ex)
        {
            throw new ArgumentException("Invalid credentials", nameof(credentials), ex);
        }
    }

    private static string? GetPassword(NetworkCredential credentials, string userName)
    {
        return userName.Equals(credentials.UserName, StringComparison.OrdinalIgnoreCase)
            ? credentials.Password
            : null;
    }

    private static void ValidateUserAndPassword(string userName, string password)
    {
        if (string.IsNullOrWhiteSpace(userName))
        {
            throw new ArgumentException("Username cannot be empty or whitespace.", nameof(userName));
        }

        // check for control characters in username and password
        if (userName.Any(char.IsControl))
        {
            throw new ArgumentException("Username cannot contain control characters.", nameof(userName));
        }

        if (password.Any(char.IsControl))
        {
            throw new ArgumentException("Password cannot contain control characters.", nameof(password));
        }

        // check for ":" in username (RFC 7616 HA1 = username:realm:password)
        if (userName.Contains(':', StringComparison.Ordinal))
        {
            throw new ArgumentException("Username cannot contain the ':' character.", nameof(userName));
        }
    }
}
