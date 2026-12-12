using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Mobile.Gateway;

// The gateway calls read their login, device and keys from HEADERS; this makes Swagger show them as input fields.
public class ProvisionHeaders : IOperationFilter
{
    public void Apply(OpenApiOperation op, OperationFilterContext ctx)
    {
        var path = ctx.ApiDescription.RelativePath?.Trim('/') ?? "";
        var q = path.IndexOf('?');
        if (q >= 0) path = path[..q];
        (string Name, string Text)[]? headers = null;
        string? summary = null;
        switch (path)
        {
            case "gateway/v1/activate":
            case "gateway/v1/activate-phone":
                headers = new[]
                {
                    ("x-api-key", "The APK's API key (one of Gateway__ApkKeys)"),
                    ("x-device-id", "The Phone ID shown on the APK's first screen. Classic staff must have activated it in MOBILE_CONTROL.")
                };
                summary = path.EndsWith("phone") ? "Same as /gateway/v1/activate (earlier name)" : "Activate: APK key + Phone ID only -> appConfig (version 5) + deviceSecret (given once)";
                break;
            case "gateway/v1/renew":
                headers = new[] { ("x-device-id", "The Phone ID (the same value sent to /activate)"), ("x-device-secret", "deviceSecret from the 200 reply of /activate (top-level field, given once; the app keeps it in EncryptedSharedPreferences)") };
                summary = "Every ~90 days (when appConfig.refreshAfter is reached): Phone ID + device secret -> fresh appConfig";
                break;
        }
        if (headers == null) return;
        op.Parameters ??= new List<OpenApiParameter>();
        foreach (var (name, text) in headers)
            op.Parameters.Add(new OpenApiParameter { Name = name, In = ParameterLocation.Header, Required = true, Description = text, Schema = new OpenApiSchema { Type = "string" } });
        op.Summary = summary;
    }
}
