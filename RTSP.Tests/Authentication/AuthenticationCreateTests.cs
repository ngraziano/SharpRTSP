using NUnit.Framework;
using Rtsp;
using Rtsp.Messages;
using System;
using System.Net;

namespace RTSP.Tests.Authentication
{
    public class AuthenticationCreateTests
    {
        private static readonly NetworkCredential Credentials = new("user", "pass");

        private const string DigestChallenge = "Digest realm=\"DS-test\", nonce=\"abc123\", random=\"xyz\", stale=\"FALSE\"";
        private const string BasicChallenge = "Basic realm=\"DS-test\"";

        [Test]
        public void CreateDigestThenBasicPicksDigest()
        {
            var result = Rtsp.Authentication.Create(Credentials, DigestChallenge + ", " + BasicChallenge);

            Assert.That(result, Is.InstanceOf<AuthenticationDigest>());
        }

        [Test]
        public void CreateBasicThenDigestPicksDigest()
        {
            var result = Rtsp.Authentication.Create(Credentials, BasicChallenge + ", " + DigestChallenge);

            Assert.That(result, Is.InstanceOf<AuthenticationDigest>());
        }

        [Test]
        public void CreateBasicOnlyPicksBasic()
        {
            var result = Rtsp.Authentication.Create(Credentials, BasicChallenge);

            Assert.That(result, Is.InstanceOf<AuthenticationBasic>());
        }

        [Test]
        public void CreateDigestOnlyPicksDigest()
        {
            var result = Rtsp.Authentication.Create(Credentials, DigestChallenge);

            Assert.That(result, Is.InstanceOf<AuthenticationDigest>());
        }

        [Test]
        public void CreateKeepsCommaInsideQuotedValue()
        {
            var result = Rtsp.Authentication.Create(Credentials, "Digest realm=\"a, Basic b\", nonce=\"n\"");

            Assert.That(result, Is.InstanceOf<AuthenticationDigest>());
            Assert.That(result.GetServerResponse(), Does.Contain("a, Basic b"));
        }

        [Test]
        public void CreateFallsBackToBasicWhenDigestIsUnusable()
        {
            // Digest without nonce cannot be built
            var result = Rtsp.Authentication.Create(Credentials, "Digest realm=\"x\", " + BasicChallenge);

            Assert.That(result, Is.InstanceOf<AuthenticationBasic>());
        }

        [Test]
        public void CreateSingleInvalidChallengeStillThrows()
        {
            Assert.That(() => Rtsp.Authentication.Create(Credentials, "Digest realm=\"x\""), Throws.InstanceOf<ArgumentException>());
            Assert.That(() => Rtsp.Authentication.Create(Credentials, "Unknown foo=\"bar\""), Throws.InstanceOf<ArgumentOutOfRangeException>());
        }

        [Test]
        public void AddHeaderKeepsRepeatedWwwAuthenticate()
        {
            var response = new RtspResponse();
            response.AddHeader("WWW-Authenticate: " + DigestChallenge);
            response.AddHeader("WWW-Authenticate: " + BasicChallenge);

            var result = Rtsp.Authentication.Create(Credentials, response.Headers["WWW-Authenticate"]!);

            Assert.That(result, Is.InstanceOf<AuthenticationDigest>());
        }

        [Test]
        public void AddHeaderStillOverwritesOtherHeaders()
        {
            var response = new RtspResponse();
            response.AddHeader("Session: first");
            response.AddHeader("Session: second");

            Assert.That(response.Headers["Session"], Is.EqualTo("second"));
        }
    }
}
