namespace Rtsp.Tests.AuthenticationUtils;

using NUnit.Framework;
using Rtsp.AuthenticationUtils;
using Rtsp.Messages;
using System;
using System.Net;

public class ServerAuthenticationBasicTests
{
    [Test]
    public void AddAuthenticateHeader()
    {
        var response = new RtspResponse();
        var auth = new ServerAuthenticationBasicSimple(new NetworkCredential("username", "password"), "Test Realm");
        auth.AddAuthenticateHeader(response, IServerAuthentication.ValidationResult.Missing);

        Assert.That(response.Headers[RtspHeaderNames.WWWAuthenticate], Is.EqualTo(@"Basic realm=""Test Realm"""));
    }

    [Test]
    [TestCase("us:er", "password")]
    [TestCase("us\ner", "password")]
    [TestCase("user", "passw\nord")]
    [TestCase("user", "passw\tord")]
    public void ThrowsExceptionForInvalidCredentials(string userName, string password)
    {
        Assert.Throws<ArgumentException>(() =>
        {
            var auth = new ServerAuthenticationBasicSimple(new NetworkCredential(userName, password), "Test Realm");
        });
    }

    [Test]
    public void ValidateReturnsValidWithCorrectCredentials()
    {
        var auth = new ServerAuthenticationBasicSimple(new NetworkCredential("username", "passw:ord"), "Test Realm");
        var request = new RtspRequest();
        request.Headers.Add("Authorization", "Basic dXNlcm5hbWU6cGFzc3c6b3Jk"); // Base64 for "username:passw:ord"
        var result = auth.Validate(request);
        Assert.AreEqual(IServerAuthentication.ValidationResult.Valid, result);
    }

    [Test]
    public void ValidateReturnsValidWithCorrectCredentialsUserCaseInsensitive()
    {
        var auth = new ServerAuthenticationBasicSimple(new NetworkCredential("UserName", "passw:ord"), "Test Realm");
        var request = new RtspRequest();
        request.Headers.Add("Authorization", "Basic dXNlcm5hbWU6cGFzc3c6b3Jk"); // Base64 for "username:passw:ord"
        var result = auth.Validate(request);
        Assert.AreEqual(IServerAuthentication.ValidationResult.Valid, result);
    }

    [Test]
    public void ValidateReturnsInvalidWithIncorrectCredentials()
    {
        var auth = new ServerAuthenticationBasicSimple(new NetworkCredential("username", "password"), "Test Realm");
        var request = new RtspRequest();
        request.Headers.Add("Authorization", "Basic dXNlcm5hbWU6cGFzc3c6b3Jk"); // Base64 for "username:passw:ord"
        var result = auth.Validate(request);
        Assert.AreEqual(IServerAuthentication.ValidationResult.Invalid, result);
    }

    [Test]
    public void ValidateReturnsMissingWhenNoAuthorizationHeader()
    {
        var auth = new ServerAuthenticationBasicSimple(new NetworkCredential("username", "password"), "Test Realm");
        var request = new RtspRequest();
        var result = auth.Validate(request);
        Assert.AreEqual(IServerAuthentication.ValidationResult.Missing, result);
    }
}
