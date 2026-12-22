namespace Oakhaven.Hosting;

/// <summary>
/// Builds the links sent in account mail. The origin comes from <c>Oakhaven:PublicUrl</c>, never from the request's
/// Host header, which a visitor controls. Without it, links use the local address and only work on this machine.
/// </summary>
public sealed class AccountLinks
{
    private readonly string origin;

    public AccountLinks(IConfiguration configuration)
    {
        var configured = configuration["Oakhaven:PublicUrl"];
        if (string.IsNullOrWhiteSpace(configured))
        {
            origin = $"http://127.0.0.1:{configuration.GetValue("Oakhaven:Port", 5188)}";
            return;
        }
        // The links carry credentials, so a public site must send them over HTTPS.
        if (!Uri.TryCreate(configured, UriKind.Absolute, out var url) || url.PathAndQuery != "/" ||
            url.Fragment.Length > 0 || url.UserInfo.Length > 0 ||
            !(url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && url.IsLoopback)))
            throw new InvalidOperationException(
                "Set Oakhaven:PublicUrl to the site's HTTPS origin, such as https://www.example.com, without a path.");
        origin = url.GetLeftPart(UriPartial.Authority);
    }

    internal string To(string path, string token) => $"{origin}{path}?code={token}";
}
