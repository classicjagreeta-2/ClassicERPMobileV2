using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Mobile.DataApi;

// Shows the headers of the login and refresh calls as input fields in Swagger.
public class AppUserHeader : IOperationFilter
{
    public void Apply(OpenApiOperation op, OperationFilterContext ctx)
    {
        var path = ctx.ApiDescription.RelativePath?.Trim('/') ?? "";
        if (path == "mobile/v1/auth/login")   // activated phone: key, sign-in token and Phone ID as headers; userId + password in the body
        {
            foreach (var (name, text) in new[] { ("x-api-key", "API 2 key (appConfig.api2.apiKey)"), ("x-signin-token", "Sign-in token from API 1 (appConfig.auth.token, appConfig version 5)"),
                                                 ("x-device-id", "The Phone ID (must be the activated phone, in M_MACHINE and registered in USER_JAG)") })
                op.Parameters.Add(new OpenApiParameter { Name = name, In = ParameterLocation.Header, Required = true, Description = text, Schema = new OpenApiSchema { Type = "string" } });
            op.Security = new List<OpenApiSecurityRequirement>();
            return;
        }
        if (path == "mobile/v1/auth/refresh")   // the refresh call: Bearer = the current (or expired) API 2 token, plus key and device
        {
            foreach (var (name, text) in new[] { ("x-api-key", "API 2 key (appConfig.api2.apiKey)"), ("x-device-id", "The Phone ID (the activated phone)") })
                op.Parameters.Add(new OpenApiParameter { Name = name, In = ParameterLocation.Header, Required = true, Description = text, Schema = new OpenApiSchema { Type = "string" } });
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
    }
}
