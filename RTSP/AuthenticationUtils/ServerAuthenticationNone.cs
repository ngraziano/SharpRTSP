namespace Rtsp.AuthenticationUtils;

using Rtsp.Messages;

public class ServerAuthenticationNone : IServerAuthentication
{
    public void AddAuthenticateHeader(RtspResponse response, IServerAuthentication.ValidationResult previousAttemptResult)
    {
        // Nothing to do here, no authentication required
    }

    public IServerAuthentication.ValidationResult Validate(RtspRequest receivedMessage)
    {
        // Nothing to do here, no authentication required
        return IServerAuthentication.ValidationResult.Valid;
    }
}
