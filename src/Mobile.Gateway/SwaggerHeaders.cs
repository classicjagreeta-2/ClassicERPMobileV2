using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Mobile.Gateway;

// The provision call reads its login from HEADERS; this makes Swagger show them as input fields.
public class ProvisionHeaders : IOperationFilter
{
    public void Apply(OpenApiOperation op, OperationFilterContext ctx)
    {
        if (ctx.ApiDescription.RelativePath?.Trim('/') != "gateway/v1/provision") return;
        foreach (var (name, text) in new[]
        {
            ("x-username", "Company login (e.g. BTLADMIN)"),
            ("x-password", "Company password"),
            ("x-api-key", "Company API key (set in MobileKeyManager)"),
            ("x-device-id", "This phone's device id. MOBILE_CONTROL.PHONE_ID blank = any phone of the company; filled = only that phone. API 2 checks it in M_MACHINE.")
        })
            op.Parameters.Add(new OpenApiParameter { Name = name, In = ParameterLocation.Header, Required = true, Description = text, Schema = new OpenApiSchema { Type = "string" } });
        op.Summary = "Get a token (and the config for the phone) with the company login, password, API key and device id";
    }
}
