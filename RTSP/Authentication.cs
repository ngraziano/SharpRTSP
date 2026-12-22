namespace Rtsp;

using Rtsp.Messages;
using System;
using System.Collections.Generic;
using System.Net;

// WWW-Authentication and Authorization Headers
public abstract class Authentication
{
    public NetworkCredential Credentials { get; }

    protected Authentication(NetworkCredential credentials)
    {
        Credentials = credentials ?? throw new ArgumentNullException(nameof(credentials));
    }

    [Obsolete("Use Rtsp.AuthenticationUtils.IServerAuthentication.AddAuthenticateHeader instead")]
    public abstract string GetServerResponse();
    public abstract string GetResponse(uint nonceCounter, string uri, string method, byte[] entityBodyBytes);
    [Obsolete("Use Rtsp.AuthenticationUtils.IServerAuthentication.Validate instead")]
    public abstract bool IsValid(RtspRequest receivedMessage);

    public static Authentication Create(NetworkCredential credential, string authenticateHeader)
    {
        ArgumentNullException.ThrowIfNull(authenticateHeader);

        // A server may offer several challenges; use the strongest we can build (Digest before Basic)
        Authentication? basic = null;
        ArgumentException? firstError = null;
        foreach (string challenge in SplitChallenges(authenticateHeader))
        {
            try
            {
                Authentication? authentication = CreateFromChallenge(credential, challenge);
                switch (authentication)
                {
                    case AuthenticationDigest:
                        return authentication;
                    default:
                        basic ??= authentication;
                        break;
                }
            }
            catch (ArgumentException ex)
            {
                firstError ??= ex;
            }
        }

        if (basic is not null)
        {
            return basic;
        }

        throw firstError ?? new ArgumentOutOfRangeException(nameof(authenticateHeader),
            $"Invalid authenticate header: {authenticateHeader}");
    }

    // Splits a comma-joined field value into challenges; commas inside quotes do not split
    private static List<string> SplitChallenges(string header)
    {
        List<string> parts = [];
        int start = 0;
        bool inQuotes = false;
        for (int i = 0; i < header.Length; i++)
        {
            if (header[i] == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (header[i] == ',' && !inQuotes)
            {
                parts.Add(header[start..i]);
                start = i + 1;
            }
        }

        parts.Add(header[start..]);

        List<string> challenges = [];
        foreach (string raw in parts)
        {
            string part = raw.Trim();
            if (part.Length == 0)
            {
                continue;
            }

            // "Scheme param=..." starts a challenge, "name=value" continues the previous one
            int space = part.IndexOf(' ', StringComparison.Ordinal);
            int equals = part.IndexOf('=', StringComparison.Ordinal);
            bool startsChallenge = challenges.Count == 0 || equals == -1 || (space != -1 && space < equals);
            if (startsChallenge)
            {
                challenges.Add(part);
            }
            else
            {
                challenges[^1] += ", " + part;
            }
        }

        return challenges;
    }

    private static Authentication? CreateFromChallenge(NetworkCredential credential, string authenticateHeader)
    {
        ArgumentNullException.ThrowIfNull(authenticateHeader);

        if (authenticateHeader.StartsWith("Basic", StringComparison.OrdinalIgnoreCase))
        {
            int spaceIndex = authenticateHeader.IndexOf(' ', StringComparison.Ordinal);

            if (spaceIndex != -1)
            {
                string parameters = authenticateHeader[++spaceIndex..];

                Dictionary<string, string> parameterNameToValueMap = ParseParameters(parameters);
                if (!parameterNameToValueMap.TryGetValue("REALM", out var realm) || realm is null)
                    throw new ArgumentException("\"realm\" parameter is not found in header",
                        nameof(authenticateHeader));
                return new AuthenticationBasic(credential, realm);
            }
        }

        if (authenticateHeader.StartsWith("Digest", StringComparison.OrdinalIgnoreCase))
        {
            int spaceIndex = authenticateHeader.IndexOf(' ', StringComparison.Ordinal);

            if (spaceIndex == -1) return null;

            var parameters = authenticateHeader[++spaceIndex..];

            var parameterNameToValueMap = ParseParameters(parameters);

            if (!parameterNameToValueMap.TryGetValue("REALM", out var realm) || realm is null)
                throw new ArgumentException("\"realm\" parameter is not found in header",
                    nameof(authenticateHeader));
            if (!parameterNameToValueMap.TryGetValue("NONCE", out var nonce) || nonce is null)
                throw new ArgumentException("\"nonce\" parameter is not found in header",
                    nameof(authenticateHeader));

            parameterNameToValueMap.TryGetValue("QOP", out var qop);

            // algorithm parameter is optional (and we default to MD5 if it is not present)
            var algorithm = AuthenticationDigest.HashAlgorithm.MD5;
            if (parameterNameToValueMap.TryGetValue("ALGORITHM", out var algorithmString))
            {
                if (string.Equals(algorithmString, "SHA-256", StringComparison.OrdinalIgnoreCase))
                    algorithm = AuthenticationDigest.HashAlgorithm.SHA256;
                else if (string.Equals(algorithmString, "MD5", StringComparison.OrdinalIgnoreCase))
                    algorithm = AuthenticationDigest.HashAlgorithm.MD5;
                else throw new ArgumentException("\"algorithm\" parameter invalid", nameof(authenticateHeader));
            }

            return new AuthenticationDigest(credential, realm, nonce, qop, algorithm);
        }

        return null;
    }

    private static Dictionary<string, string> ParseParameters(string parameters)
    {
        Dictionary<string, string> parameterNameToValueMap = [with(StringComparer.OrdinalIgnoreCase)];

        int parameterStartOffset = 0;
        while (parameterStartOffset < parameters.Length)
        {
            int equalsSignIndex = parameters.IndexOf('=', parameterStartOffset, StringComparison.Ordinal);

            if (equalsSignIndex == -1)
            {
                break;
            }

            int parameterNameLength = equalsSignIndex - parameterStartOffset;
            string parameterName = parameters.Substring(parameterStartOffset, parameterNameLength).Trim()
                .ToUpperInvariant();

            ++equalsSignIndex;

            int nonSpaceIndex = equalsSignIndex;

            if (nonSpaceIndex == parameters.Length)
            {
                break;
            }

            while (parameters[nonSpaceIndex] == ' ')
            {
                if (++nonSpaceIndex == parameters.Length)
                {
                    break;
                }
            }

            int parameterValueStartPos;
            int parameterValueEndPos;
            int commaIndex;

            if (parameters[nonSpaceIndex] == '\"')
            {
                parameterValueStartPos = parameters.IndexOf('\"', equalsSignIndex, StringComparison.Ordinal);

                if (parameterValueStartPos == -1)
                {
                    break;
                }

                ++parameterValueStartPos;

                parameterValueEndPos = parameters.IndexOf('\"', parameterValueStartPos, StringComparison.Ordinal);

                if (parameterValueEndPos == -1)
                {
                    break;
                }

                commaIndex = parameters.IndexOf(',', parameterValueEndPos + 1, StringComparison.Ordinal);

                parameterStartOffset = commaIndex != -1 ? ++commaIndex : parameters.Length;
            }
            else
            {
                parameterValueStartPos = nonSpaceIndex;

                commaIndex = parameters.IndexOf(',', ++nonSpaceIndex, StringComparison.Ordinal);

                if (commaIndex != -1)
                {
                    parameterValueEndPos = commaIndex;
                    parameterStartOffset = ++commaIndex;
                }
                else
                {
                    parameterValueEndPos = parameters.Length;
                    parameterStartOffset = parameterValueEndPos;
                }
            }

            int parameterValueLength = parameterValueEndPos - parameterValueStartPos;
            parameterNameToValueMap[parameterName] = parameters.Substring(parameterValueStartPos, parameterValueLength);
        }

        return parameterNameToValueMap;
    }
}