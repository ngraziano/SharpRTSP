namespace Rtsp.AuthenticationUtils;

using Rtsp.Messages;
using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

public class ServerAuthenticationDigest : IServerAuthentication
{
    public const string AUTHENTICATION_PREFIX = "Digest ";

    public enum HashAlgorithm
    {
        MD5,
        SHA256,
    }

    public enum QopMode
    {
        None,
        Auth,
        AuthInt,
    }

    public static readonly TimeSpan DefaultNonceLifetime = TimeSpan.FromMinutes(5);

    private const int NonceTimestampSize = sizeof(long);
    private const int NonceRandomSize = 8;
    private const int NonceHmacSize = 32;
    private const int NonceBinarySize = NonceTimestampSize + NonceRandomSize + NonceHmacSize;
    private const int NonceHexLength = NonceBinarySize * 2;

    private readonly Func<string, string?> _getPassword;
    private readonly string _realm;
    private readonly HashAlgorithm _algorithm;
    private readonly QopMode _qop;
    private readonly TimeSpan _nonceLifetime;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly byte[] _hmacKey;
    private readonly NonceCountTracker _nonceCounts = new();

    private long _minValidIssuedAtMs = long.MinValue;

    public ServerAuthenticationDigest(
        Func<string, string?> getPassword,
        string realm,
        HashAlgorithm algorithm = HashAlgorithm.MD5,
        QopMode qop = QopMode.Auth,
        TimeSpan? nonceLifetime = null)
        : this(getPassword, realm, algorithm, qop, nonceLifetime, utcNow: null)
    {
    }

    internal ServerAuthenticationDigest(
        Func<string, string?> getPassword,
        string realm,
        HashAlgorithm algorithm,
        QopMode qop,
        TimeSpan? nonceLifetime,
        Func<DateTimeOffset>? utcNow)
    {
        ArgumentNullException.ThrowIfNull(getPassword);
        ArgumentException.ThrowIfNullOrWhiteSpace(realm);

        if (realm.Any(c => char.IsControl(c) || c == '"'))
        {
            throw new ArgumentException("Realm cannot contain control characters or double quotes.", nameof(realm));
        }

        if (algorithm is not (HashAlgorithm.MD5 or HashAlgorithm.SHA256))
        {
            throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "Unsupported hash algorithm.");
        }

        if (qop == QopMode.AuthInt)
        {
            throw new NotSupportedException("qop=\"auth-int\" is not supported yet.");
        }

        if (qop is not (QopMode.None or QopMode.Auth))
        {
            throw new ArgumentOutOfRangeException(nameof(qop), qop, "Unsupported qop mode.");
        }

        TimeSpan effectiveLifetime = nonceLifetime ?? DefaultNonceLifetime;
        if (effectiveLifetime != Timeout.InfiniteTimeSpan && effectiveLifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(nonceLifetime), nonceLifetime, "Nonce lifetime must be positive or Timeout.InfiniteTimeSpan.");
        }

        _getPassword = getPassword;
        _realm = realm;
        _algorithm = algorithm;
        _qop = qop;
        _nonceLifetime = effectiveLifetime;
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        _hmacKey = RandomNumberGenerator.GetBytes(32);
    }

    public string Realm => _realm;
    public HashAlgorithm Algorithm => _algorithm;
    public QopMode Qop => _qop;

    public void InvalidateNonces() => Interlocked.Exchange(ref _minValidIssuedAtMs, _utcNow().ToUnixTimeMilliseconds());

    public void AddAuthenticateHeader(RtspResponse response, IServerAuthentication.ValidationResult previousAttemptResult)
    {
        ArgumentNullException.ThrowIfNull(response);

        string nonce = CreateSignedNonce(_utcNow().ToUnixTimeMilliseconds());

        var sb = new StringBuilder();
        sb.Append(AUTHENTICATION_PREFIX);
        sb.Append("realm=\"").Append(_realm).Append('"');
        sb.Append(", nonce=\"").Append(nonce).Append('"');

        if (_qop == QopMode.Auth)
        {
            sb.Append(", qop=\"auth\"");
        }

        // algorithm defaults to MD5 (some clients may not expect an algorithm=MD5 parameter)
        if (_algorithm == HashAlgorithm.SHA256)
        {
            sb.Append(", algorithm=SHA-256");
        }

        if (previousAttemptResult == IServerAuthentication.ValidationResult.Expired)
        {
            sb.Append(", stale=true");
        }

        response.AddHeader($"{RtspHeaderNames.WWWAuthenticate}: {sb}");
    }

    public IServerAuthentication.ValidationResult Validate(RtspRequest receivedMessage)
    {
        ArgumentNullException.ThrowIfNull(receivedMessage);

        if (!receivedMessage.Headers.TryGetValue(RtspHeaderNames.Authorization, out var authorization)
            || string.IsNullOrWhiteSpace(authorization)
            || !authorization!.StartsWith(AUTHENTICATION_PREFIX, StringComparison.OrdinalIgnoreCase))
        {
            return IServerAuthentication.ValidationResult.Missing;
        }

        string valueStr = authorization[AUTHENTICATION_PREFIX.Length..];
        if (!TryParseDigestParameters(valueStr, out var parameters))
        {
            return IServerAuthentication.ValidationResult.Invalid;
        }

        if (parameters.Username.IsEmpty
            || parameters.Realm.IsEmpty
            || parameters.Nonce.IsEmpty
            || parameters.Uri.IsEmpty
            || parameters.Response.IsEmpty)
        {
            return IServerAuthentication.ValidationResult.Invalid;
        }

        if (!parameters.Realm.Equals(_realm, StringComparison.Ordinal))
        {
            return IServerAuthentication.ValidationResult.Invalid;
        }

        if (!IsAlgorithmMatch(parameters.Algorithm))
        {
            return IServerAuthentication.ValidationResult.Invalid;
        }

        if (!IsQopMatch(parameters))
        {
            return IServerAuthentication.ValidationResult.Invalid;
        }

        var (isNonceValid, issuedAtMs) = ValidateNonce(parameters.Nonce);
        if (!isNonceValid)
        {
            return IServerAuthentication.ValidationResult.Invalid;
        }

        string method = receivedMessage.Request;
        if (string.IsNullOrEmpty(method))
        {
            return IServerAuthentication.ValidationResult.Invalid;
        }

        string? password = _getPassword(parameters.Username.ToString());
        if (password is null)
        {
            return IServerAuthentication.ValidationResult.Invalid;
        }

        using var hashAlgorithm = CreateHashAlgorithm(_algorithm);
        string ha1 = CalculateHash(hashAlgorithm, $"{parameters.Username}:{parameters.Realm}:{password}");
        string ha2 = CalculateHash(hashAlgorithm, $"{method}:{parameters.Uri}");

        string expectedResponse = _qop == QopMode.Auth
            ? CalculateHash(hashAlgorithm, $"{ha1}:{parameters.Nonce}:{parameters.Nc}:{parameters.Cnonce}:{parameters.Qop}:{ha2}")
            : CalculateHash(hashAlgorithm, $"{ha1}:{parameters.Nonce}:{ha2}");

        if (!FixedTimeEqualsHex(parameters.Response, expectedResponse))
        {
            return IServerAuthentication.ValidationResult.Invalid;
        }

        long expiredUpToMs = _nonceLifetime == Timeout.InfiniteTimeSpan
            ? long.MinValue
            : _utcNow().ToUnixTimeMilliseconds() - (long)_nonceLifetime.TotalMilliseconds;
        expiredUpToMs = Math.Max(expiredUpToMs, Interlocked.Read(ref _minValidIssuedAtMs));

        if (issuedAtMs <= expiredUpToMs)
        {
            return IServerAuthentication.ValidationResult.Expired;
        }

        if (_qop == QopMode.None)
        {
            return IServerAuthentication.ValidationResult.Valid;
        }

        uint nc = uint.Parse(parameters.Nc, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return _nonceCounts.RegisterAndValidate(parameters.Nonce.ToString(), issuedAtMs, nc, expiredUpToMs) switch
        {
            NonceCountResult.Ok => IServerAuthentication.ValidationResult.Valid,
            NonceCountResult.Expired => IServerAuthentication.ValidationResult.Expired,
            _ => IServerAuthentication.ValidationResult.Invalid,
        };

    }

    private bool IsAlgorithmMatch(ReadOnlySpan<char> clientAlgorithm)
    {
        // Some clients (including SharpRTSP's AuthenticationDigest) omit algorithm in Authorization
        // even when replying to an algorithm=SHA-256 challenge; verify using the configured algorithm.
        if (clientAlgorithm.IsEmpty)
        {
            return true;
        }

        return _algorithm switch
        {
            HashAlgorithm.MD5 => clientAlgorithm.Equals("MD5", StringComparison.OrdinalIgnoreCase),
            HashAlgorithm.SHA256 => clientAlgorithm.Equals("SHA-256", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    private bool IsQopMatch(in DigestParameters parameters)
    {
        if (_qop == QopMode.None)
        {
            return parameters.Qop.IsEmpty;
        }

        if (!parameters.Qop.Equals("auth", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (parameters.Cnonce.IsEmpty || parameters.Nc.IsEmpty)
        {
            return false;
        }

        return IsValidNonceCount(parameters.Nc);
    }

    private static bool IsValidNonceCount(ReadOnlySpan<char> nc)
    {
        if (nc.Length is 0 or > 8)
        {
            return false;
        }


        foreach (char c in nc)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        return uint.TryParse(nc, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint value) && value > 0;
    }

    private string CreateSignedNonce(long issuedAtMs)
    {
        Span<byte> buffer = stackalloc byte[NonceBinarySize];
        BinaryPrimitives.WriteInt64BigEndian(buffer[0..NonceTimestampSize], issuedAtMs);

        RandomNumberGenerator.Fill(buffer[NonceTimestampSize..(NonceTimestampSize + NonceRandomSize)]);

        HMACSHA256.HashData(_hmacKey,
            buffer[..(NonceTimestampSize + NonceRandomSize)],
            buffer[(NonceTimestampSize + NonceRandomSize)..]);

        return Convert.ToHexStringLower(buffer);
    }

    private (bool Valid, long IssuedAtMs) ValidateNonce(ReadOnlySpan<char> nonce)
    {
        if (nonce.Length != NonceHexLength) return (false, 0);


        Span<byte> buffer = stackalloc byte[NonceBinarySize];
        if (Convert.FromHexString(nonce, buffer, out _, out _) != OperationStatus.Done) return (false, 0);

        const int SignedSize = NonceTimestampSize + NonceRandomSize;
        Span<byte> mac = stackalloc byte[NonceHmacSize];
        HMACSHA256.HashData(_hmacKey, buffer[..SignedSize], mac);
        if (!CryptographicOperations.FixedTimeEquals(mac, buffer[SignedSize..])) return (false, 0);

        long issuedAtMs = BinaryPrimitives.ReadInt64BigEndian(buffer);
        return (true, issuedAtMs);
    }

    private static bool TryParseDigestParameters(ReadOnlySpan<char> headerParameters, out DigestParameters result)
    {
        result = default;

        while (!headerParameters.IsEmpty)
        {
            headerParameters = headerParameters.TrimStart(" ,");

            if (headerParameters.IsEmpty)
            {
                break;
            }

            int equalsIndex = headerParameters.IndexOf("=", StringComparison.Ordinal);
            if (equalsIndex <= 0)
            {
                return false;
            }

            var key = headerParameters[..equalsIndex].Trim();
            headerParameters = headerParameters[(equalsIndex + 1)..].TrimStart();

            if (headerParameters.IsEmpty)
            {
                return false;
            }

            ReadOnlySpan<char> value;
            if (headerParameters[0] == '"')
            {
                headerParameters = headerParameters[1..];
                var valueBuilder = new StringBuilder();
                bool closed = false;
                while (!headerParameters.IsEmpty)
                {
                    char c = headerParameters[0];
                    headerParameters = headerParameters[1..];
                    if (c == '\\' && !headerParameters.IsEmpty)
                    {
                        valueBuilder.Append(headerParameters[0]);
                        headerParameters = headerParameters[1..];
                    }
                    else if (c == '"')
                    {
                        closed = true;
                        break;
                    }
                    else
                    {
                        valueBuilder.Append(c);
                    }
                }

                if (!closed)
                {
                    return false;
                }

                value = valueBuilder.ToString();

                headerParameters = headerParameters.TrimStart();

                if (!headerParameters.IsEmpty)
                {
                    if (headerParameters[0] != ',')
                    {
                        return false;
                    }

                    headerParameters = headerParameters[1..];
                }
            }
            else
            {
                int commaIndex = headerParameters.IndexOf(",", StringComparison.Ordinal);
                if (commaIndex == -1)
                {
                    value = headerParameters.TrimEnd();
                    headerParameters = headerParameters[headerParameters.Length..];
                }
                else
                {
                    value = headerParameters[..commaIndex].TrimEnd();
                    headerParameters = headerParameters[(commaIndex + 1)..];
                }
            }

            AssignParameter(ref result, key, value);
        }

        return true;
    }

    private static void AssignParameter(ref DigestParameters parameters, ReadOnlySpan<char> key, ReadOnlySpan<char> value)
    {
        if (key.Equals("username", StringComparison.OrdinalIgnoreCase))
        {
            parameters.Username = value;
        }
        else if (key.Equals("realm", StringComparison.OrdinalIgnoreCase))
        {
            parameters.Realm = value;
        }
        else if (key.Equals("nonce", StringComparison.OrdinalIgnoreCase))
        {
            parameters.Nonce = value;
        }
        else if (key.Equals("uri", StringComparison.OrdinalIgnoreCase))
        {
            parameters.Uri = value;
        }
        else if (key.Equals("response", StringComparison.OrdinalIgnoreCase))
        {
            parameters.Response = value;
        }
        else if (key.Equals("algorithm", StringComparison.OrdinalIgnoreCase))
        {
            parameters.Algorithm = value;
        }
        else if (key.Equals("qop", StringComparison.OrdinalIgnoreCase))
        {
            parameters.Qop = value;
        }
        else if (key.Equals("nc", StringComparison.OrdinalIgnoreCase))
        {
            parameters.Nc = value;
        }
        else if (key.Equals("cnonce", StringComparison.OrdinalIgnoreCase))
        {
            parameters.Cnonce = value;
        }
    }

    private static System.Security.Cryptography.HashAlgorithm CreateHashAlgorithm(HashAlgorithm algorithm) =>
        algorithm switch
        {
            HashAlgorithm.SHA256 => SHA256.Create(),
            _ => MD5.Create(),
        };

    private static string CalculateHash(System.Security.Cryptography.HashAlgorithm hashAlgorithm, string input)
    {
        byte[] inputBytes = Encoding.UTF8.GetBytes(input);
        byte[] hash = hashAlgorithm.ComputeHash(inputBytes);
        return Convert.ToHexStringLower(hash);
    }



    private static bool FixedTimeEqualsHex(ReadOnlySpan<char> actualHex, string expectedLowerHex)
    {
        if (actualHex.Length != expectedLowerHex.Length)
        {
            return false;
        }

        int expectedBytesLen = expectedLowerHex.Length / 2;
        byte[] actualBytes = new byte[expectedBytesLen];
        byte[] expectedBytes = new byte[expectedBytesLen];
        if (Convert.FromHexString(actualHex, actualBytes, out _, out _) != System.Buffers.OperationStatus.Done
            || Convert.FromHexString(expectedLowerHex, expectedBytes, out _, out _) != System.Buffers.OperationStatus.Done)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes);
    }

    private ref struct DigestParameters
    {
        public ReadOnlySpan<char> Username;
        public ReadOnlySpan<char> Realm;
        public ReadOnlySpan<char> Nonce;
        public ReadOnlySpan<char> Uri;
        public ReadOnlySpan<char> Response;
        public ReadOnlySpan<char> Algorithm;
        public ReadOnlySpan<char> Qop;
        public ReadOnlySpan<char> Nc;
        public ReadOnlySpan<char> Cnonce;
    }
}
