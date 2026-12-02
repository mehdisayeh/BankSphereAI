namespace BankSphere.Gateway;

internal static class BrowserAuthHarness
{
    internal static void MapBrowserAuthHarness(this WebApplication app)
    {
        Map("/app", "index.html", "text/html; charset=utf-8");
        Map("/app/auth/callback", "index.html", "text/html; charset=utf-8");
        Map("/app/auth-harness.js", "auth-harness.js", "text/javascript; charset=utf-8");

        void Map(string route, string file, string contentType)
        {
            app.MapGet(route, (HttpContext http) =>
            {
                http.Response.Headers.CacheControl = "no-store";
                http.Response.Headers["Content-Security-Policy"] =
                    "default-src 'none'; script-src 'self'; connect-src 'self'; base-uri 'none'; frame-ancestors 'none'; form-action 'none'";
                http.Response.Headers["Referrer-Policy"] = "no-referrer";
                http.Response.Headers["X-Content-Type-Options"] = "nosniff";
                return Results.File(Path.Combine(app.Environment.WebRootPath, "auth-harness", file), contentType);
            }).AllowAnonymous();
        }
    }
}
