using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Mobile.Gateway;

// The gateway calls read their login, device and keys from HEADERS; this makes Swagger show them as input fields.
public class ProvisionHeaders : IOperationFilter
{
    const string Device = "This phone's device id (Android ID / identifierForVendor). API 2 checks it in M_MACHINE.PHONE_ID.";

    public void Apply(OpenApiOperation op, OperationFilterContext ctx)
    {
        var path = ctx.ApiDescription.RelativePath?.Trim('/') ?? "";
        var q = path.IndexOf('?');
        if (q >= 0) path = path[..q];
        (string Name, string Text)[]? headers = null;
        string? summary = null;
        switch (path)
        {
            case "gateway/v1/provision":
                headers = new[]
                {
                    ("x-username", "Company login (e.g. BTLADMIN)"),
                    ("x-password", "Company password"),
                    ("x-api-key", "Company API key (set in MobileKeyManager)"),
                    ("x-device-id", "This phone's device id. MOBILE_CONTROL.PHONE_ID blank = any phone of the company; filled = only that phone. API 2 checks it in M_MACHINE.")
                };
                summary = "Older apps: get a token (and the config for the phone) with the company login, password, API key and device id";
                break;
            case "gateway/v1/activate":
                headers = new[]
                {
                    ("x-username", "Shared login built into the APK (Gateway__AppUser)"),
                    ("x-password", "Shared password built into the APK (Gateway__AppPassword)"),
                    ("x-api-key", "Shared API key built into the APK (Gateway__AppApiKey)"),
                    ("x-device-id", Device),
                    ("x-activation-code", "One-time code from POST /gateway/v1/admin/activation-code, e.g. ABCDE-FGHJK")
                };
                summary = "First start of a phone: shared app login + one-time activation code -> appConfig + deviceSecret";
                break;
            case "gateway/v1/renew":
                headers = new[] { ("x-device-id", Device), ("x-device-secret", "appConfig.deviceSecret received at activation (or the last reset)") };
                summary = "Every ~30 days (refreshAfter): device id + device secret -> fresh appConfig";
                break;
            case "gateway/v1/reset":
                headers = new[] { ("x-device-id", Device), ("x-device-secret", "The current appConfig.deviceSecret") };
                summary = "Reset: device id + device secret -> appConfig with a NEW deviceSecret (the old one stops working)";
                break;
            case "gateway/v1/admin/activation-code":
            case "gateway/v1/admin/device-status":
            case "gateway/v1/admin/devices":
                headers = new[] { ("x-admin-key", "Gateway__AdminKey. Accepted only from an address in Gateway__AdminAllowedIps (empty = this server only)") };
                summary = path.EndsWith("activation-code") ? "Office: issue a one-time activation code for a customer (body: ctrlId, optional userId, hours 1-168)"
                        : path.EndsWith("device-status") ? "Office: block (active=false) or re-enable (active=true) one phone"
                        : "Office: list the phones of one customer";
                break;
        }
        if (headers == null) return;
        op.Parameters ??= new List<OpenApiParameter>();
        foreach (var (name, text) in headers)
            op.Parameters.Add(new OpenApiParameter { Name = name, In = ParameterLocation.Header, Required = true, Description = text, Schema = new OpenApiSchema { Type = "string" } });
        op.Summary = summary;
    }
}
