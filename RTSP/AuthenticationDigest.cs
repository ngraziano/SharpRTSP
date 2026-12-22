namespace Rtsp;

using Rtsp.Messages;
using System;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;


// WWW-Authentication and Authorization Headers
public class AuthenticationDigest : Authentication
{
    public enum HashAlgorithm { MD5, SHA256 };

    private readonly string _realm;
    private readonly string _nonce;
    private readonly string? _qop;
    private readonly string _cnonce;
    private readonly HashAlgorithm _algorithm;

    public AuthenticationDigest(NetworkCredential credentials, string realm, string nonce, string? qop) :
        this(credentials, realm, nonce, qop, HashAlgorithm.MD5)
    {
    }

    public AuthenticationDigest(NetworkCredential credentials, string realm, string nonce, string? qop, HashAlgorithm algorithm) : base(credentials)
    {
        _realm = realm ?? throw new ArgumentNullException(nameof(realm));
        _nonce = nonce ?? throw new ArgumentNullException(nameof(nonce));

        if (!string.IsNullOrEmpty(qop))
        {
            int commaIndex = qop!.IndexOf(',', StringComparison.OrdinalIgnoreCase);
            _qop = commaIndex > -1 ? qop![..commaIndex] : qop;
        }
        uint cnonce = (uint)Guid.NewGuid().GetHashCode();
        _cnonce = cnonce.ToString("X8");
        _algorithm = algorithm;
    }


    [Obsolete("Use Rtsp.AuthenticationUtils.IServerAuthentication.AddAuthenticateHeader instead")]
    public override string GetServerResponse()
    {
        string result = $"Digest realm=\"{_realm}\", nonce=\"{_nonce}\"";

        // algorithm defaults to MD5 (some clients may not expect an algorithm=MD5 parameter
        if (_algorithm == HashAlgorithm.SHA256) result += $", algorithm=SHA-256";

        if(!string.IsNullOrEmpty(_qop)) throw new NotSupportedException("qop is not supported");

        return result;
    }

    public override string GetResponse(uint nonceCounter, string uri, string method,
        byte[] entityBodyBytes)
    {
        using var hashAlgorithm = CreateHashAlgorithm(_algorithm);

        string ha1 = CalculateHash(hashAlgorithm, $"{Credentials.UserName}:{_realm}:{Credentials.Password}");
        string ha2Argument = $"{method}:{uri}";
        bool hasQop = !string.IsNullOrEmpty(_qop);

        if (hasQop && _qop!.Equals("auth-int", StringComparison.InvariantCultureIgnoreCase))
        {
            ha2Argument = $"{ha2Argument}:{CalculateHash(hashAlgorithm, entityBodyBytes)}";
        }
        string ha2 = CalculateHash(hashAlgorithm, ha2Argument);

        StringBuilder sb = new();
        sb.AppendFormat(CultureInfo.InvariantCulture, "Digest username=\"{0}\", realm=\"{1}\", nonce=\"{2}\", uri=\"{3}\"", Credentials.UserName, _realm, _nonce, uri);
        if (!hasQop)
        {
            string response = CalculateHash(hashAlgorithm, $"{ha1}:{_nonce}:{ha2}");
            sb.AppendFormat(CultureInfo.InvariantCulture, ", response=\"{0}\"", response);
        }
        else
        {
            string response = CalculateHash(hashAlgorithm, $"{ha1}:{_nonce}:{nonceCounter:X8}:{_cnonce}:{_qop}:{ha2}");
            sb.AppendFormat(CultureInfo.InvariantCulture, ", response=\"{0}\", cnonce=\"{1}\", nc=\"{2:X8}\", qop=\"{3}\"", response, _cnonce, nonceCounter, _qop);
        }

        return sb.ToString();
    }

    [Obsolete("Use Rtsp.AuthenticationUtils.IServerAuthentication.Validate instead")]
    public override bool IsValid(RtspRequest receivedMessage)
    {
        if(!string.IsNullOrEmpty(_qop)) throw new NotSupportedException("qop is not supported");

        string? authorization = receivedMessage.Headers["Authorization"];

        // Check Username, URI, Nonce and the MD5 hashed Response
        if (authorization?.StartsWith("Digest ", StringComparison.Ordinal) == true)
        {
            // remove 'Digest '
            var valueStr = authorization[7..];
            ReadOnlySpan<char> username = [];
            ReadOnlySpan<char> realm = [];
            ReadOnlySpan<char> nonce = [];
            ReadOnlySpan<char> uri = [];
            ReadOnlySpan<char> response = [];
            HashAlgorithm algorithm = HashAlgorithm.MD5; // algorithm is optional, and defaults to MD5


            Span<Range> tuple = stackalloc Range[3];
            foreach (string value in valueStr.Split(','))
            {
                var valueSpan = value.AsSpan().Trim();
                var tupleNb = valueSpan.Split(tuple, '=');
                if (tupleNb != 2)
                {
                    continue;
                }

                var key = valueSpan[tuple[0]];
                var var = valueSpan[tuple[1]].Trim([' ', '\"']);
                if (key.Equals("username", StringComparison.OrdinalIgnoreCase))
                {
                    username = var;
                }
                else if (key.Equals("realm", StringComparison.OrdinalIgnoreCase))
                {
                    realm = var;
                }
                else if (key.Equals("nonce", StringComparison.OrdinalIgnoreCase))
                {
                    nonce = var;
                }
                else if (key.Equals("uri", StringComparison.OrdinalIgnoreCase))
                {
                    uri = var;
                }
                else if (key.Equals("response", StringComparison.OrdinalIgnoreCase))
                {
                    response = var;
                }
                else if (key.Equals("algorithm", StringComparison.OrdinalIgnoreCase))
                {
                    if (var.Equals("MD5", StringComparison.OrdinalIgnoreCase)) algorithm = HashAlgorithm.MD5;
                    else if (var.Equals("SHA-256", StringComparison.OrdinalIgnoreCase)) algorithm = HashAlgorithm.SHA256;
                }
            }

            // Create the MD5 Hash using all parameters passed in the Auth Header with the 
            // addition of the 'Password'
            using var hashAlgorithm = CreateHashAlgorithm(algorithm);

            string hashA1 = CalculateHash(hashAlgorithm, username.ToString() + ":" + realm.ToString() + ":" + Credentials.Password);
            string hashA2 = CalculateHash(hashAlgorithm, receivedMessage.RequestTyped.ToString() + ":" + uri.ToString());
            string expectedResponse = CalculateHash(hashAlgorithm, hashA1 + ":" + nonce.ToString() + ":" + hashA2);

            // Check if everything matches
            // ToDo - extract paths from the URIs (ignoring SETUP's trackID)
            return (username.Equals(Credentials.UserName, StringComparison.OrdinalIgnoreCase))
                && (realm.Equals(_realm, StringComparison.OrdinalIgnoreCase))
                && (nonce.Equals(_nonce, StringComparison.OrdinalIgnoreCase))
                && (response.Equals(expectedResponse, StringComparison.OrdinalIgnoreCase));
        }
        return false;
    }

    private static System.Security.Cryptography.HashAlgorithm CreateHashAlgorithm(HashAlgorithm algorithm) =>
        algorithm switch
        {
            HashAlgorithm.SHA256 => SHA256.Create(),
            /* default is MD5 */
            _ => MD5.Create(),
        };

    private static string CalculateHash(System.Security.Cryptography.HashAlgorithm hashAlgorithm, string input)
    {
        byte[] inputBytes = Encoding.UTF8.GetBytes(input);
        return CalculateHash(hashAlgorithm, inputBytes);
    }
    private static string CalculateHash(System.Security.Cryptography.HashAlgorithm hashAlgorithm, byte[] input)
    {
        byte[] hash = hashAlgorithm.ComputeHash(input);

        var output = new StringBuilder();
        foreach (var t in hash)
        {
            output.Append(t.ToString("x2"));
        }

        return output.ToString();
    }
}