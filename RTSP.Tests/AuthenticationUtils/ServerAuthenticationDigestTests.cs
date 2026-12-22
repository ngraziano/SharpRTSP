namespace Rtsp.Tests.AuthenticationUtils;

using NUnit.Framework;
using Rtsp.AuthenticationUtils;
using Rtsp.Messages;
using System;
using System.Collections.Generic;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;

public class ServerAuthenticationDigestTests
{
    private const string Realm = "Test Realm";
    private const string StreamUri = "rtsp://localhost:8554/live";

    private static readonly DateTimeOffset StartTime = new(2026, 12, 17, 20, 0, 0, TimeSpan.Zero);

    private static readonly NetworkCredential DefaultCredentials = new("user", "password");

    #region Challenge

    [Test]
    public void AddAuthenticateHeader_DefaultsToMd5AndAuthQop()
    {
        var auth = new ServerAuthenticationDigestSimple(DefaultCredentials, Realm);

        string header = GetChallenge(auth, IServerAuthentication.ValidationResult.Missing);

        Assert.That(header, Does.StartWith("Digest "));
        Assert.That(header, Does.Contain($@"realm=""{Realm}"""));
        Assert.That(header, Does.Contain(@"qop=""auth"""));
        Assert.That(header, Does.Match(@"nonce=""[0-9a-f]{96}"""));
        Assert.That(header, Does.Not.Contain("algorithm"));
        Assert.That(header, Does.Not.Contain("stale"));
    }

    [Test]
    public void AddAuthenticateHeader_Sha256IncludesAlgorithm()
    {
        var auth = new ServerAuthenticationDigestSimple(
            DefaultCredentials,
            Realm,
            ServerAuthenticationDigest.HashAlgorithm.SHA256,
            ServerAuthenticationDigest.QopMode.Auth);

        string header = GetChallenge(auth, IServerAuthentication.ValidationResult.Missing);

        Assert.That(header, Does.Contain("algorithm=SHA-256"));
        Assert.That(header, Does.Contain(@"qop=""auth"""));
    }

    [Test]
    public void AddAuthenticateHeader_QopNoneOmitsQop()
    {
        var auth = new ServerAuthenticationDigestSimple(
            DefaultCredentials,
            Realm,
            ServerAuthenticationDigest.HashAlgorithm.MD5,
            ServerAuthenticationDigest.QopMode.None);

        string header = GetChallenge(auth, IServerAuthentication.ValidationResult.Missing);

        Assert.That(header, Does.Not.Contain("qop"));
    }

    [Test]
    public void AddAuthenticateHeader_ExpiredIncludesStaleTrue()
    {
        var auth = new ServerAuthenticationDigestSimple(DefaultCredentials, Realm);

        string header = GetChallenge(auth, IServerAuthentication.ValidationResult.Expired);

        Assert.That(header, Does.Contain("stale=true"));
    }

    [Test]
    public void AddAuthenticateHeader_IssuesDifferentNonceForEachChallenge()
    {
        var auth = new ServerAuthenticationDigestSimple(DefaultCredentials, Realm);

        string nonce1 = ExtractNonce(GetChallenge(auth, IServerAuthentication.ValidationResult.Missing));
        string nonce2 = ExtractNonce(GetChallenge(auth, IServerAuthentication.ValidationResult.Missing));

        Assert.That(nonce2, Is.Not.EqualTo(nonce1));
    }

    #endregion

    #region Construction

    [Test]
    public void Constructor_QopAuthIntThrowsNotSupportedException()
    {
        Assert.Throws<NotSupportedException>(() =>
        {
            _ = new ServerAuthenticationDigestSimple(
                DefaultCredentials,
                Realm,
                ServerAuthenticationDigest.HashAlgorithm.MD5,
                ServerAuthenticationDigest.QopMode.AuthInt);
        });
    }

    [Test]
    [TestCase("us:er", "password")]
    [TestCase("us\ner", "password")]
    [TestCase("user", "passw\nord")]
    [TestCase("user", "passw\tord")]
    [TestCase("", "password")]
    [TestCase("   ", "password")]
    public void Simple_ThrowsExceptionForInvalidCredentials(string userName, string password)
    {
        Assert.Throws<ArgumentException>(() =>
        {
            _ = new ServerAuthenticationDigestSimple(new NetworkCredential(userName, password), Realm);
        });
    }

    #endregion

    #region Validation

    [Test]
    [TestCase(ServerAuthenticationDigest.HashAlgorithm.MD5, ServerAuthenticationDigest.QopMode.Auth)]
    [TestCase(ServerAuthenticationDigest.HashAlgorithm.SHA256, ServerAuthenticationDigest.QopMode.Auth)]
    [TestCase(ServerAuthenticationDigest.HashAlgorithm.MD5, ServerAuthenticationDigest.QopMode.None)]
    [TestCase(ServerAuthenticationDigest.HashAlgorithm.SHA256, ServerAuthenticationDigest.QopMode.None)]
    public void Validate_RoundTripWithClientAuthentication_ReturnsValid(
        ServerAuthenticationDigest.HashAlgorithm algorithm,
        ServerAuthenticationDigest.QopMode qop)
    {
        var credentials = new NetworkCredential("user", "passw:ord");
        var serverAuth = new ServerAuthenticationDigestSimple(credentials, Realm, algorithm, qop);

        string challenge = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);
        var request = CreateAuthenticatedRequest(credentials, challenge, "rtsp://127.0.0.1:8554/stream", "PLAY");

        Assert.That(serverAuth.Validate(request), Is.EqualTo(IServerAuthentication.ValidationResult.Valid));
    }

    [Test]
    public void Validate_MultiUserLookup_ValidatesDifferentUsersAndRejectsUnknown()
    {
        var users = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["alice"] = "secret1",
            ["bob"] = "secret2",
        };
        var serverAuth = new ServerAuthenticationDigest(
            username => users.TryGetValue(username, out var pwd) ? pwd : null,
            Realm,
            ServerAuthenticationDigest.HashAlgorithm.SHA256,
            ServerAuthenticationDigest.QopMode.Auth);

        string challenge = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);

        var bobRequest = CreateAuthenticatedRequest(new NetworkCredential("bob", "secret2"), challenge, StreamUri, "DESCRIBE");
        Assert.That(serverAuth.Validate(bobRequest), Is.EqualTo(IServerAuthentication.ValidationResult.Valid));

        var unknownRequest = CreateAuthenticatedRequest(new NetworkCredential("charlie", "secret3"), challenge, StreamUri, "DESCRIBE");
        Assert.That(serverAuth.Validate(unknownRequest), Is.EqualTo(IServerAuthentication.ValidationResult.Invalid));
    }

    [Test]
    public void Validate_ReturnsMissingWhenNoOrOtherSchemeAuthorizationHeader()
    {
        var auth = new ServerAuthenticationDigestSimple(DefaultCredentials, Realm);

        var requestWithoutHeader = new RtspRequestPlay();
        Assert.That(auth.Validate(requestWithoutHeader), Is.EqualTo(IServerAuthentication.ValidationResult.Missing));

        var requestWithBasic = new RtspRequestPlay();
        requestWithBasic.Headers.Add(RtspHeaderNames.Authorization, "Basic dXNlcjpwYXNzd29yZA==");
        Assert.That(auth.Validate(requestWithBasic), Is.EqualTo(IServerAuthentication.ValidationResult.Missing));
    }

    [Test]
    public void Validate_ReturnsInvalidForWrongPassword()
    {
        var serverAuth = new ServerAuthenticationDigestSimple(new NetworkCredential("user", "correct"), Realm);

        string challenge = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);
        var request = CreateAuthenticatedRequest(new NetworkCredential("user", "wrong"), challenge, StreamUri, "PLAY");

        Assert.That(serverAuth.Validate(request), Is.EqualTo(IServerAuthentication.ValidationResult.Invalid));
    }

    [Test]
    public void Validate_ReturnsInvalidForWrongRealm()
    {
        var serverAuth = new ServerAuthenticationDigestSimple(DefaultCredentials, Realm);

        string challenge = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);
        string wrongRealmChallenge = challenge.Replace(Realm, "Other Realm", StringComparison.Ordinal);
        var request = CreateAuthenticatedRequest(DefaultCredentials, wrongRealmChallenge, StreamUri, "PLAY");

        Assert.That(serverAuth.Validate(request), Is.EqualTo(IServerAuthentication.ValidationResult.Invalid));
    }

    [Test]
    public void Validate_ReturnsInvalidForAlgorithmMismatch()
    {
        var serverAuth = new ServerAuthenticationDigestSimple(
            DefaultCredentials,
            Realm,
            ServerAuthenticationDigest.HashAlgorithm.SHA256);

        string challenge = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);
        string downgradedChallenge = challenge.Replace(", algorithm=SHA-256", string.Empty, StringComparison.Ordinal);
        var request = CreateAuthenticatedRequest(DefaultCredentials, downgradedChallenge, StreamUri, "PLAY");

        Assert.That(serverAuth.Validate(request), Is.EqualTo(IServerAuthentication.ValidationResult.Invalid));
    }

    [Test]
    public void Validate_AcceptsExplicitAlgorithmHeaderAndRejectsMismatchedExplicitAlgorithm()
    {
        var sha256Server = new ServerAuthenticationDigestSimple(
            DefaultCredentials,
            Realm,
            ServerAuthenticationDigest.HashAlgorithm.SHA256);
        string sha256Challenge = GetChallenge(sha256Server, IServerAuthentication.ValidationResult.Missing);

        var validRequest = CreateAuthenticatedRequest(DefaultCredentials, sha256Challenge, StreamUri, "PLAY");
        validRequest.Headers[RtspHeaderNames.Authorization] += ", algorithm=\"SHA-256\"";
        Assert.That(sha256Server.Validate(validRequest), Is.EqualTo(IServerAuthentication.ValidationResult.Valid));

        var md5Server = new ServerAuthenticationDigestSimple(
            DefaultCredentials,
            Realm,
            ServerAuthenticationDigest.HashAlgorithm.MD5);
        string md5Challenge = GetChallenge(md5Server, IServerAuthentication.ValidationResult.Missing);

        var mismatchedRequest = CreateAuthenticatedRequest(DefaultCredentials, md5Challenge, StreamUri, "PLAY");
        mismatchedRequest.Headers[RtspHeaderNames.Authorization] += ", algorithm=SHA-256";
        Assert.That(md5Server.Validate(mismatchedRequest), Is.EqualTo(IServerAuthentication.ValidationResult.Invalid));
    }

    [Test]
    public void Validate_ReturnsInvalidForForgedNonce()
    {
        var serverAuth = new ServerAuthenticationDigestSimple(DefaultCredentials, Realm);

        // Same length as a genuine nonce, so the HMAC check (not the length check) is what rejects it
        string forgedNonce = new('a', 96);
        string fakeChallenge = $@"Digest realm=""{Realm}"", nonce=""{forgedNonce}"", qop=""auth""";
        var request = CreateAuthenticatedRequest(DefaultCredentials, fakeChallenge, StreamUri, "PLAY");

        Assert.That(serverAuth.Validate(request), Is.EqualTo(IServerAuthentication.ValidationResult.Invalid));
    }

    [Test]
    public void Validate_ReturnsInvalidForTamperedNonce()
    {
        var serverAuth = new ServerAuthenticationDigestSimple(DefaultCredentials, Realm);

        string challenge = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);
        string nonce = ExtractNonce(challenge);
        // Flip the first hex digit of the timestamp
        string tamperedNonce = (nonce[0] == '0' ? '1' : '0') + nonce[1..];
        string tamperedChallenge = challenge.Replace(nonce, tamperedNonce, StringComparison.Ordinal);
        var request = CreateAuthenticatedRequest(DefaultCredentials, tamperedChallenge, StreamUri, "PLAY");

        Assert.That(serverAuth.Validate(request), Is.EqualTo(IServerAuthentication.ValidationResult.Invalid));
    }

    [Test]
    public void Validate_AcceptsUnquotedQopAndNcAndSupportsCommasInUri()
    {
        var serverAuth = new ServerAuthenticationDigestSimple(
            DefaultCredentials,
            "My, Realm",
            ServerAuthenticationDigest.HashAlgorithm.MD5,
            ServerAuthenticationDigest.QopMode.Auth);

        string challenge = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);
        var request = CreateAuthenticatedRequest(DefaultCredentials, challenge, "rtsp://localhost:8554/live?a=1,2", "DESCRIBE");
        request.Headers[RtspHeaderNames.Authorization] = request.Headers[RtspHeaderNames.Authorization]!
            .Replace(@"qop=""auth""", "qop=auth", StringComparison.Ordinal)
            .Replace(@"nc=""00000001""", "nc=00000001", StringComparison.Ordinal);

        Assert.That(serverAuth.Validate(request), Is.EqualTo(IServerAuthentication.ValidationResult.Valid));
    }

    #endregion

    #region Nonce count (replay protection)

    [Test]
    public void Validate_RejectsReplayedRequest()
    {
        var serverAuth = new ServerAuthenticationDigestSimple(DefaultCredentials, Realm);
        string challenge = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);
        var request = CreateAuthenticatedRequest(DefaultCredentials, challenge, StreamUri, "PLAY");

        Assert.That(serverAuth.Validate(request), Is.EqualTo(IServerAuthentication.ValidationResult.Valid));
        Assert.That(serverAuth.Validate(request), Is.EqualTo(IServerAuthentication.ValidationResult.Invalid));
    }

    [Test]
    public void Validate_AcceptsIncreasingNonceCounts()
    {
        var serverAuth = new ServerAuthenticationDigestSimple(DefaultCredentials, Realm);
        string challenge = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);

        for (uint nc = 1; nc <= 5; nc++)
        {
            var request = CreateAuthenticatedRequest(DefaultCredentials, challenge, StreamUri, "PLAY", nc);
            Assert.That(serverAuth.Validate(request), Is.EqualTo(IServerAuthentication.ValidationResult.Valid), $"nc={nc}");
        }
    }

    [Test]
    public void Validate_AcceptsOutOfOrderNonceCountsOnceEachWithinWindow()
    {
        var serverAuth = new ServerAuthenticationDigestSimple(DefaultCredentials, Realm);
        string challenge = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);

        var nc3 = CreateAuthenticatedRequest(DefaultCredentials, challenge, StreamUri, "PLAY", 3);
        var nc2 = CreateAuthenticatedRequest(DefaultCredentials, challenge, StreamUri, "PLAY", 2);
        var nc1 = CreateAuthenticatedRequest(DefaultCredentials, challenge, StreamUri, "PLAY", 1);

        Assert.That(serverAuth.Validate(nc3), Is.EqualTo(IServerAuthentication.ValidationResult.Valid));
        Assert.That(serverAuth.Validate(nc1), Is.EqualTo(IServerAuthentication.ValidationResult.Valid));
        Assert.That(serverAuth.Validate(nc2), Is.EqualTo(IServerAuthentication.ValidationResult.Valid));

        Assert.That(serverAuth.Validate(nc1), Is.EqualTo(IServerAuthentication.ValidationResult.Invalid));
        Assert.That(serverAuth.Validate(nc2), Is.EqualTo(IServerAuthentication.ValidationResult.Invalid));
        Assert.That(serverAuth.Validate(nc3), Is.EqualTo(IServerAuthentication.ValidationResult.Invalid));
    }

    [Test]
    public void Validate_RejectsNonceCountOlderThanWindow()
    {
        var serverAuth = new ServerAuthenticationDigestSimple(DefaultCredentials, Realm);
        string challenge = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);

        var recent = CreateAuthenticatedRequest(DefaultCredentials, challenge, StreamUri, "PLAY", 100);
        var tooOld = CreateAuthenticatedRequest(DefaultCredentials, challenge, StreamUri, "PLAY", 1);

        Assert.That(serverAuth.Validate(recent), Is.EqualTo(IServerAuthentication.ValidationResult.Valid));
        Assert.That(serverAuth.Validate(tooOld), Is.EqualTo(IServerAuthentication.ValidationResult.Invalid));
    }

    [Test]
    public void Validate_TracksNonceCountIndependentlyPerNonce()
    {
        var serverAuth = new ServerAuthenticationDigestSimple(DefaultCredentials, Realm);

        // Two clients, each with its own nonce, both start at nc=1
        string challengeA = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);
        string challengeB = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);

        var requestA = CreateAuthenticatedRequest(DefaultCredentials, challengeA, StreamUri, "PLAY");
        var requestB = CreateAuthenticatedRequest(DefaultCredentials, challengeB, StreamUri, "PLAY");

        Assert.That(serverAuth.Validate(requestA), Is.EqualTo(IServerAuthentication.ValidationResult.Valid));
        Assert.That(serverAuth.Validate(requestB), Is.EqualTo(IServerAuthentication.ValidationResult.Valid));
    }

    [Test]
    public void Validate_DoesNotConsumeNonceCountWhenResponseIsWrong()
    {
        var serverAuth = new ServerAuthenticationDigestSimple(DefaultCredentials, Realm);
        string challenge = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);

        var forged = CreateAuthenticatedRequest(new NetworkCredential("user", "wrong"), challenge, StreamUri, "PLAY", 1);
        var legitimate = CreateAuthenticatedRequest(DefaultCredentials, challenge, StreamUri, "PLAY", 1);

        Assert.That(serverAuth.Validate(forged), Is.EqualTo(IServerAuthentication.ValidationResult.Invalid));
        Assert.That(serverAuth.Validate(legitimate), Is.EqualTo(IServerAuthentication.ValidationResult.Valid));
    }

    #endregion

    #region Nonce lifetime

    [Test]
    public void Validate_NonceExpiresAfterLifetimeAndStaleChallengeAllowsRetry()
    {
        DateTimeOffset now = StartTime;
        var serverAuth = new ServerAuthenticationDigestSimple(
            DefaultCredentials,
            Realm,
            ServerAuthenticationDigest.HashAlgorithm.MD5,
            ServerAuthenticationDigest.QopMode.Auth,
            nonceLifetime: TimeSpan.FromMinutes(4),
            utcNow: () => now);

        // t = 0: first nonce
        string challenge1 = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);
        var request1 = CreateAuthenticatedRequest(DefaultCredentials, challenge1, StreamUri, "OPTIONS", 1);
        Assert.That(serverAuth.Validate(request1), Is.EqualTo(IServerAuthentication.ValidationResult.Valid));

        // t = 2 min: second nonce issued, the first one is still valid (nc must keep increasing)
        now = now.AddMinutes(2);
        string challenge2 = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);
        Assert.That(ExtractNonce(challenge2), Is.Not.EqualTo(ExtractNonce(challenge1)));

        var request1Again = CreateAuthenticatedRequest(DefaultCredentials, challenge1, StreamUri, "OPTIONS", 2);
        Assert.That(serverAuth.Validate(request1Again), Is.EqualTo(IServerAuthentication.ValidationResult.Valid));

        var request2 = CreateAuthenticatedRequest(DefaultCredentials, challenge2, StreamUri, "OPTIONS", 1);
        Assert.That(serverAuth.Validate(request2), Is.EqualTo(IServerAuthentication.ValidationResult.Valid));

        // t = 4 min: first nonce expired (4 min >= lifetime), second one still valid (2 min < lifetime)
        now = now.AddMinutes(2);
        var request1Expired = CreateAuthenticatedRequest(DefaultCredentials, challenge1, StreamUri, "OPTIONS", 3);
        Assert.That(serverAuth.Validate(request1Expired), Is.EqualTo(IServerAuthentication.ValidationResult.Expired));

        var request2Again = CreateAuthenticatedRequest(DefaultCredentials, challenge2, StreamUri, "OPTIONS", 2);
        Assert.That(serverAuth.Validate(request2Again), Is.EqualTo(IServerAuthentication.ValidationResult.Valid));

        // Server answers Expired with stale=true and a fresh nonce; the retry succeeds
        string staleChallenge = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Expired);
        Assert.That(staleChallenge, Does.Contain("stale=true"));
        Assert.That(ExtractNonce(staleChallenge), Is.Not.EqualTo(ExtractNonce(challenge1)));

        var retryRequest = CreateAuthenticatedRequest(DefaultCredentials, staleChallenge, StreamUri, "OPTIONS");
        Assert.That(serverAuth.Validate(retryRequest), Is.EqualTo(IServerAuthentication.ValidationResult.Valid));
    }

    [Test]
    public void Validate_ExpiredNonceWithWrongPasswordIsInvalidNotExpired()
    {
        DateTimeOffset now = StartTime;
        var serverAuth = new ServerAuthenticationDigestSimple(
            DefaultCredentials,
            Realm,
            ServerAuthenticationDigest.HashAlgorithm.MD5,
            ServerAuthenticationDigest.QopMode.Auth,
            nonceLifetime: TimeSpan.FromMinutes(1),
            utcNow: () => now);

        string challenge = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);
        var request = CreateAuthenticatedRequest(new NetworkCredential("user", "wrong"), challenge, StreamUri, "PLAY");

        now = now.AddMinutes(2);
        Assert.That(serverAuth.Validate(request), Is.EqualTo(IServerAuthentication.ValidationResult.Invalid));
    }

    [Test]
    public void Validate_QopNoneNonceExpiresAfterLifetime()
    {
        DateTimeOffset now = StartTime;
        var serverAuth = new ServerAuthenticationDigestSimple(
            DefaultCredentials,
            Realm,
            ServerAuthenticationDigest.HashAlgorithm.MD5,
            ServerAuthenticationDigest.QopMode.None,
            nonceLifetime: TimeSpan.FromMinutes(1),
            utcNow: () => now);

        string challenge = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);
        var request = CreateAuthenticatedRequest(DefaultCredentials, challenge, StreamUri, "PLAY");
        Assert.That(serverAuth.Validate(request), Is.EqualTo(IServerAuthentication.ValidationResult.Valid));

        now = now.AddMinutes(2);
        Assert.That(serverAuth.Validate(request), Is.EqualTo(IServerAuthentication.ValidationResult.Expired));
    }

    [Test]
    public void InvalidateNonces_ExpiresPreviouslyIssuedNonces()
    {
        DateTimeOffset now = StartTime;
        var serverAuth = new ServerAuthenticationDigestSimple(
            DefaultCredentials,
            Realm,
            ServerAuthenticationDigest.HashAlgorithm.SHA256,
            ServerAuthenticationDigest.QopMode.Auth,
            nonceLifetime: TimeSpan.FromMinutes(10),
            utcNow: () => now);

        string challenge1 = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);
        now = now.AddSeconds(10);
        string challenge2 = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);

        serverAuth.InvalidateNonces();
        now = now.AddSeconds(10);

        var request1 = CreateAuthenticatedRequest(DefaultCredentials, challenge1, StreamUri, "DESCRIBE");
        var request2 = CreateAuthenticatedRequest(DefaultCredentials, challenge2, StreamUri, "DESCRIBE");
        Assert.That(serverAuth.Validate(request1), Is.EqualTo(IServerAuthentication.ValidationResult.Expired));
        Assert.That(serverAuth.Validate(request2), Is.EqualTo(IServerAuthentication.ValidationResult.Expired));

        // A nonce issued after the invalidation is accepted
        string challenge3 = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Expired);
        Assert.That(challenge3, Does.Contain("stale=true"));
        var request3 = CreateAuthenticatedRequest(DefaultCredentials, challenge3, StreamUri, "DESCRIBE");
        Assert.That(serverAuth.Validate(request3), Is.EqualTo(IServerAuthentication.ValidationResult.Valid));
    }

    [Test]
    public void Validate_InfiniteNonceLifetimeDoesNotExpire()
    {
        DateTimeOffset now = StartTime;
        var serverAuth = new ServerAuthenticationDigestSimple(
            DefaultCredentials,
            Realm,
            ServerAuthenticationDigest.HashAlgorithm.MD5,
            ServerAuthenticationDigest.QopMode.Auth,
            nonceLifetime: Timeout.InfiniteTimeSpan,
            utcNow: () => now);

        string challenge = GetChallenge(serverAuth, IServerAuthentication.ValidationResult.Missing);
        var request = CreateAuthenticatedRequest(DefaultCredentials, challenge, StreamUri, "PLAY");

        now = now.AddDays(30);
        Assert.That(serverAuth.Validate(request), Is.EqualTo(IServerAuthentication.ValidationResult.Valid));
    }

    #endregion

    #region Helpers

    private static string GetChallenge(IServerAuthentication auth, IServerAuthentication.ValidationResult previousResult)
    {
        var response = new RtspResponse();
        auth.AddAuthenticateHeader(response, previousResult);
        return response.Headers[RtspHeaderNames.WWWAuthenticate]!;
    }

    private static RtspRequest CreateAuthenticatedRequest(
        NetworkCredential credentials,
        string wwwAuthenticate,
        string uri,
        string method,
        uint nonceCount = 1)
    {
        var clientAuth = Authentication.Create(credentials, wwwAuthenticate);
        var request = new RtspRequest
        {
            Command = $"{method} {uri} RTSP/1.0",
        };
        string header = clientAuth.GetResponse(nonceCount, uri, method, []);
        request.Headers.Add(RtspHeaderNames.Authorization, header);
        return request;
    }

    private static string ExtractNonce(string wwwAuthenticate)
    {
        var match = Regex.Match(wwwAuthenticate, @"nonce=""([^""]+)""");
        Assert.That(match.Success, Is.True, $"Nonce not found in {wwwAuthenticate}");
        return match.Groups[1].Value;
    }

    #endregion
}