namespace Rtsp.AuthenticationUtils;

using System;
using System.Linq;
using System.Net;

public class ServerAuthenticationBasicSimple : ServerAuthenticationBasic
{
    private static bool ValidateCredentials(NetworkCredential credentials, string userName, string password)
    {
        return userName.Equals(credentials.UserName, StringComparison.OrdinalIgnoreCase) && password.Equals(credentials.Password, StringComparison.Ordinal);
    }

    public ServerAuthenticationBasicSimple(NetworkCredential credentials, string realm) : base((u, p) => ValidateCredentials(credentials, u, p), realm)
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

    private static void ValidateUserAndPassword(string userName, string password)
    {
        // check for control characters in username and password
        if (userName.Any(c => char.IsControl(c)))
        {
            throw new ArgumentException("Username cannot contain control characters.", nameof(userName));
        }

        if (password.Any(c => char.IsControl(c)))
        {
            throw new ArgumentException("Password cannot contain control characters.", nameof(password));
        }

        // check for ":" in username
        if (userName.Contains(':', StringComparison.Ordinal))
        {
            throw new ArgumentException("Username cannot contain the ':' character.", nameof(userName));
        }
    }
}
