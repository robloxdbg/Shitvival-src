using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Rbx.Api.Infrastructure;


public class ApiException(int status, int code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public int Code { get; } = code;

    public static ApiException BadRequest(int code, string msg) => new(400, code, msg);
    public static ApiException NotFound(string msg = "Not found") => new(404, 0, msg);
    public static ApiException Forbidden(int code, string msg) => new(403, code, msg);
    public static ApiException Unauthorized() => new(401, 0, "Authorization has been denied for this request.");
    public static ApiException Conflict(int code, string msg) => new(409, code, msg);
}

public record ApiError(int Code, string Message);
public record ApiErrorEnvelope(IReadOnlyList<ApiError> Errors)
{
    public static ApiErrorEnvelope One(int code, string message) => new([new ApiError(code, message)]);
}

public class ApiExceptionFilter : IExceptionFilter
{
    public void OnException(ExceptionContext ctx)
    {
        if (ctx.Exception is ApiException e)
        {
            ctx.Result = new ObjectResult(ApiErrorEnvelope.One(e.Code, e.Message)) { StatusCode = e.Status };
            ctx.ExceptionHandled = true;
        }
    }
}

public static class ValidationResponse
{
    
    public static IActionResult Factory(ActionContext ctx)
    {
        var msg = ctx.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).FirstOrDefault(m => !string.IsNullOrEmpty(m)) ?? "The request is invalid.";
        return new BadRequestObjectResult(ApiErrorEnvelope.One(0, msg));
    }
}
