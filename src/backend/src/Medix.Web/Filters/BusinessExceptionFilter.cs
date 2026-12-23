using Medix.Infrastructure.Web;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Medix.Web.Filters;

/// <summary>Shows expected business failures on screen (JSON for AJAX, a message for forms) instead of an error page.</summary>
public sealed class BusinessExceptionFilter(ITempDataDictionaryFactory tempData) : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (BusinessExceptions.ToError(context.Exception) is not { } error)
        {
            return;
        }

        var request = context.HttpContext.Request;
        bool isAjax = request.Headers.XRequestedWith == "XMLHttpRequest"
            || context.ActionDescriptor.Parameters.Any(p => p.BindingInfo?.BindingSource == BindingSource.Body);

        if (isAjax)
        {
            int status = error.Type switch
            {
                ErrorType.Validation => StatusCodes.Status400BadRequest,
                ErrorType.NotFound => StatusCodes.Status404NotFound,
                ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
                ErrorType.Forbidden => StatusCodes.Status403Forbidden,
                _ => StatusCodes.Status409Conflict,
            };
            context.Result = new ObjectResult(new { code = error.Code, error = error.Message }) { StatusCode = status };
        }
        else
        {
            tempData.GetTempData(context.HttpContext)["Error"] = error.Message;
            context.Result = new LocalRedirectResult(BackUrl(request));
        }

        context.ExceptionHandled = true;
    }

    /// <summary>The page the form was posted from, when it belongs to this host; otherwise the home page.</summary>
    private static string BackUrl(HttpRequest request) =>
        HttpMethods.IsPost(request.Method)
        && Uri.TryCreate(request.Headers.Referer.ToString(), UriKind.Absolute, out var referer)
        && string.Equals(referer.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase)
        && !referer.PathAndQuery.StartsWith("//", StringComparison.Ordinal)
            ? referer.PathAndQuery
            : "/";
}
