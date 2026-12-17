namespace Rtsp.AuthenticationUtils;

using Rtsp.Messages;
using System;
using System.Text;

public class ServerAuthenticationBasic(Func<string, string, bool> validateCredentials, string realm) : IServerAuthentication
{
    public const string AUTHENTICATION_PREFIX = "Basic ";
    private readonly string _realm = realm;
    private readonly Func<string, string, bool> _validateCredentials = validateCredentials;

    public void AddAuthenticateHeader(RtspResponse response, IServerAuthentication.ValidationResult previousAttemptResult)
    {
        string authenticateHeader = $@"{AUTHENTICATION_PREFIX}realm=""{_realm}""";
        response.Headers.Add(RtspHeaderNames.WWWAuthenticate, authenticateHeader);
    }

    public IServerAuthentication.ValidationResult Validate(RtspRequest receivedMessage)
    {
        if (!receivedMessage.Headers.TryGetValue(RtspHeaderNames.Authorization, out var authorization))
        {
            return IServerAuthentication.ValidationResult.Missing;
        }

        if (string.IsNullOrWhiteSpace(authorization) || !authorization!.StartsWith(AUTHENTICATION_PREFIX, StringComparison.OrdinalIgnoreCase))
        {
            return IServerAuthentication.ValidationResult.Missing;
        }

        var base64Str =  authorization[AUTHENTICATION_PREFIX.Length..];

        try
        {
            byte[] data = Convert.FromBase64String(base64Str);
            var decoded = Encoding.UTF8.GetString(data);

            return decoded.Split(':', 2) switch
            {
                [string username, string password] when _validateCredentials(username, password) => IServerAuthentication.ValidationResult.Valid,
                _ => IServerAuthentication.ValidationResult.Invalid,
            };

        }
        catch
        {
            return IServerAuthentication.ValidationResult.Invalid;
        }

    }
}
