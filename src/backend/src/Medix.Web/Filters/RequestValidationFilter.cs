using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Medix.Web.Filters;

/// <summary>
/// Runs the registered FluentValidation validator for every JSON body posted to an MVC action, so screens
/// go through the same rules as the /api endpoints.
/// </summary>
public sealed class RequestValidationFilter : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        foreach (var parameter in context.ActionDescriptor.Parameters)
        {
            if (parameter.BindingInfo?.BindingSource != BindingSource.Body)
            {
                continue;
            }

            if (!context.ActionArguments.TryGetValue(parameter.Name, out object? value) || value is null)
            {
                context.Result = new BadRequestObjectResult(new { code = "request.invalid", error = "البيانات المرسلة غير صحيحة" });
                return;
            }

            var validatorType = typeof(IValidator<>).MakeGenericType(value.GetType());
            if (context.HttpContext.RequestServices.GetService(validatorType) is not IValidator validator)
            {
                continue;
            }

            var result = await validator.ValidateAsync(new ValidationContext<object>(value), context.HttpContext.RequestAborted);
            if (!result.IsValid)
            {
                context.Result = new BadRequestObjectResult(new
                {
                    code = "request.validation",
                    error = string.Join(" — ", result.Errors.Select(e => e.ErrorMessage).Distinct()),
                });
                return;
            }
        }

        await next();
    }
}
