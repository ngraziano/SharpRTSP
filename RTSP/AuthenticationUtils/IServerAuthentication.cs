namespace Rtsp.AuthenticationUtils;

using Rtsp.Messages;
using System;
using System.Collections.Generic;
using System.Text;

public interface IServerAuthentication
{
    public enum ValidationResult
    {
        Valid,
        Invalid,
        Missing,
        Expired,
    }

    static bool NeedRetry(ValidationResult result) => result == ValidationResult.Missing || result == ValidationResult.Expired;

    abstract ValidationResult Validate(RtspRequest receivedMessage);

    abstract void AddAuthenticateHeader(RtspResponse response, ValidationResult previousAttemptResult);
}
