namespace Archive.Web.Hosting;

/// <summary>What every answer tells the browser not to do.</summary>
/// <remarks>
/// Messages are drawn as text and never as markup, so none of this should ever matter. It is here
/// for the day one of them is not: a script from a message would find no way to run, no other site
/// to send anything to, and no frame to hide in.
/// </remarks>
public sealed class PageHeaders(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var headers = context.Response.Headers;

        // Style attributes are allowed and style sheets from elsewhere are not: the framework's
        // long lists position themselves with the former.
        headers.ContentSecurityPolicy =
            "default-src 'self'; style-src 'self'; style-src-attr 'unsafe-inline'; img-src 'self' data:; "
            + "object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
        headers.XContentTypeOptions = "nosniff";

        // An address names a person by id. It goes to no one else.
        headers["Referrer-Policy"] = "no-referrer";
        headers["X-Robots-Tag"] = "noindex, nofollow";

        return next(context);
    }
}
