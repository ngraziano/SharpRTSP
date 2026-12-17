namespace Rtsp.Tests.AuthenticationUtils;

using NUnit.Framework;
using Rtsp.AuthenticationUtils;
using Rtsp.Messages;

public class ServerAuthenticationNoneTests
{
    [Test]
    public void AddAuthenticateHeaderDoesNothing()
    {
        var response = new RtspResponse();
        var auth = new ServerAuthenticationNone();
        auth.AddAuthenticateHeader(response, IServerAuthentication.ValidationResult.Missing);
        Assert.IsEmpty(response.Headers);
    }

    [Test]
    public void ValidateReturnsValidWithoutAuthentication()
    {
        var request = new RtspRequest();
        var auth = new ServerAuthenticationNone();
        var result = auth.Validate(request);
        Assert.AreEqual(IServerAuthentication.ValidationResult.Valid, result);
    }

    [Test]
    public void ValidateReturnsValidWithAuthentication()
    {
        var request = new RtspRequest();
        request.Headers.Add("Authorization", "Basic dXNlcm5hbWVAZGVm");
        var auth = new ServerAuthenticationNone();
        var result = auth.Validate(request);
        Assert.AreEqual(IServerAuthentication.ValidationResult.Valid, result);
    }
}
