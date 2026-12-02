namespace BankSphere.Gateway;

internal static class Workspace
{
    internal static void MapWorkspace(this WebApplication app, string directory)
    {
        if (!Path.IsPathFullyQualified(directory))
            throw new InvalidOperationException("The workspace directory must be absolute.");

        var root = Path.GetFullPath(directory);
        var index = Path.Combine(root, "index.html");
        if (!File.Exists(index))
            throw new InvalidOperationException("The workspace build is missing index.html.");

        app.MapGet("/app", Shell).AllowAnonymous();
        app.MapGet("/app/auth/callback", Shell).AllowAnonymous();
        app.MapGet("/app/assets/{name}", (string name, HttpContext http) =>
        {
            if (name.Length > 160 || !name.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '_' or '-'))
                return Results.NotFound();
            var contentType = Path.GetExtension(name) switch
            {
                ".js" => "text/javascript; charset=utf-8",
                ".css" => "text/css; charset=utf-8",
                _ => null
            };
            var path = Path.Combine(root, "assets", name);
            if (contentType is null || !File.Exists(path))
                return Results.NotFound();
            http.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(path, contentType);
        }).AllowAnonymous();

        IResult Shell(HttpContext http)
        {
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers["Content-Security-Policy"] =
                "default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; base-uri 'none'; frame-ancestors 'none'; form-action 'none'";
            http.Response.Headers["Referrer-Policy"] = "no-referrer";
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(index, "text/html; charset=utf-8");
        }
    }
}
