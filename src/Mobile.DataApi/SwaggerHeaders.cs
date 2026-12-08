using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Mobile.DataApi;

// Face, consent and attendance calls need header x-app-user (the ERP user signed in on the phone); this shows it as an input field in Swagger.
public class AppUserHeader : IOperationFilter
{
    const string UserText = "The ERP user signed in on the phone (e.g. AYAN). Required when the company's user check is on (items user-login / user-schema-link): " +
                            "the user must be in USER_JAG and have access in USER_SCHEMA_LINK. Leave empty when the check is off.";

    public void Apply(OpenApiOperation op, OperationFilterContext ctx)
    {
        var path = ctx.ApiDescription.RelativePath?.Trim('/') ?? "";
        if (path == "mobile/v1/auth/token")   // the token call: two header boxes, no Bearer needed
        {
            foreach (var (name, text, req) in new[] { ("x-api-key", "API 2 key (appConfig.api2.apiKey)", true), ("x-signin-token", "Sign-in token from API 1 (appConfig.auth.token)", true),
                                                      ("x-device-id", "This phone's device id; must be in the machine master (M_MACHINE.PHONE_ID) for the company's LOCA / UNIT", false),
                                                      ("x-app-user", UserText, false) })
                op.Parameters.Add(new OpenApiParameter { Name = name, In = ParameterLocation.Header, Required = req, Description = text, Schema = new OpenApiSchema { Type = "string" } });
            op.Security = new List<OpenApiSecurityRequirement>();
            return;
        }
        if (path == "mobile/v1/auth/refresh")   // the refresh call: Bearer = the current (or expired) API 2 token, plus key and device
        {
            foreach (var (name, text, req) in new[] { ("x-api-key", "API 2 key (appConfig.api2.apiKey)", true), ("x-device-id", "This phone's device id", true),
                                                      ("x-app-user", UserText + " Must be the same user as in the token.", false) })
                op.Parameters.Add(new OpenApiParameter { Name = name, In = ParameterLocation.Header, Required = req, Description = text, Schema = new OpenApiSchema { Type = "string" } });
            return;
        }
        if (path == "mobile/v1/masters/{key}" && ctx.ApiDescription.HttpMethod == "GET")   // paging of big masters
        {
            foreach (var p in op.Parameters ?? new List<OpenApiParameter>())
            {
                if (p.Name == "offset") p.Description = "Optional. First row to skip (0, 5000, 10000 ...). Send together with limit.";
                if (p.Name == "limit") p.Description = "Optional. Rows per page (1-20000). Leave offset and limit empty to get the whole master. " +
                                                       "Use it for big masters (employee, kamjari): Swagger cannot display a whole 15 MB reply.";
            }
            op.Summary = "Read a master: whole, or one page with offset + limit (reply has total and hasMore)";
            return;
        }
        if (!(path.StartsWith("mobile/v1/face-") || path.StartsWith("mobile/v1/import-eye"))) return;
        op.Parameters.Add(new OpenApiParameter
        {
            Name = "x-app-user", In = ParameterLocation.Header, Required = false,
            Description = "The ERP user signed in on the phone, e.g. AYAN: required when the company has a user-login master (the user must be in it). " +
                          "Without one, leave it out: the mobile login (MOBILE_CONTROL) is used.",
            Schema = new OpenApiSchema { Type = "string" }
        });
    }
}
