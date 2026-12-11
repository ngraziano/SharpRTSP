namespace Rtsp.Messages;

/// <summary>
/// Class containing helper constant for general use headers.
/// </summary>
public static class RtspHeaderNames
{
    public const string ContentBase = "Content-Base";
    public const string ContentEncoding = "Content-Encoding";
    public const string ContentLength = "Content-Length";
    public const string ContentType = "Content-Type";

    public const string Public = "Public";
    public const string Session = "Session";
    public const string Transport = "Transport";
    public const string CSeq = "CSeq";

    public const string WWWAuthenticate = "WWW-Authenticate";
    public const string ProxyAuthenticate = "Proxy-Authenticate";
    public const string Authorization = "Authorization";

    public const string RateControl = "Rate-Control";
    public const string Require = "Require";

    public const string Range = "Range";
    public const string Scale = "Scale";
}
