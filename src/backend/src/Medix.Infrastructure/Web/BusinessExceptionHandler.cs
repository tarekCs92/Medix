using Medix.Infrastructure.Auth;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Medix.Infrastructure.Web;

/// <summary>Maps expected failures raised as exceptions to a normal <see cref="Error"/>.</summary>
public static class BusinessExceptions
{
    public static Error? ToError(Exception exception) => exception switch
    {
        BusinessRuleException rule => rule.Error,
        DbUpdateConcurrencyException => Error.Conflict(
            "system.concurrency",
            "حد تاني عدّل نفس البيانات في نفس الوقت، حدّث الصفحة وحاول مرة ثانية"),
        _ => null,
    };
}

/// <summary>Turns expected business failures into ProblemDetails for /api instead of a 500.</summary>
internal sealed class BusinessExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (!MedixAuth.IsApiRequest(httpContext.Request) || BusinessExceptions.ToError(exception) is not { } error)
        {
            return false;
        }

        await error.ToProblem().ExecuteAsync(httpContext);
        return true;
    }
}
