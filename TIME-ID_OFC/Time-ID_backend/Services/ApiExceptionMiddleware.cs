using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using TimeId.Operations;

namespace TimeId.Services;

public sealed class ApiExceptionMiddleware(RequestDelegate next, ILogger<ApiExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (DomainError error) when (!context.Response.HasStarted)
        {
            context.Response.StatusCode = error.Status;
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsJsonAsync(new { title = error.Message, status = error.Status });
        }
        catch (Exception error) when (!context.Response.HasStarted)
        {
            logger.LogError(error, "Falha inesperada ao processar {Method} {Path}", context.Request.Method, context.Request.Path);
            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsJsonAsync(new { title = "Ocorreu um erro inesperado.", status = 500 });
        }
    }
}
