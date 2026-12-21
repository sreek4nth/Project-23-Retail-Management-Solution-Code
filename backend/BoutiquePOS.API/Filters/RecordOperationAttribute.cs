using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace BoutiquePOS.API.Filters;

// W2 slice 7 (check W2-08): journals a keyed posting request (see OperationJournal). Pending is
// written before the action; Posted or Failed after it, with the response's own safe error text
// (an exception is recorded only as "server_error" + the correlation ID). Journal errors are
// logged and never change the posting's response.
[AttributeUsage(AttributeTargets.Method)]
public sealed class RecordOperationAttribute : Attribute, IAsyncActionFilter
{
    public RecordOperationAttribute(string operationType) => OperationType = operationType;

    public string OperationType { get; }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        var services = http.RequestServices;
        var logger = services.GetRequiredService<ILogger<RecordOperationAttribute>>();
        var tenant = services.GetRequiredService<ITenantContext>();
        var user = services.GetRequiredService<ICurrentUserContext>();
        var db = services.GetRequiredService<IAppDbContext>();

        var key = http.Request.Headers.TryGetValue("Idempotency-Key", out var raw) ? raw.ToString().Trim() : null;
        var journal = !string.IsNullOrEmpty(key) && key.Length <= OperationJournal.MaxKeyLength
                      && tenant.IsResolved && user.UserId != Guid.Empty;
        if (journal)
        {
            try
            {
                await OperationJournal.StartAsync(db, tenant.TenantId, OperationType, key!, http.TraceIdentifier, user.UserId, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Operation journal start failed for {OperationType}", OperationType);
                journal = false;
            }
        }

        var executed = await next();
        if (!journal) return;

        try
        {
            // Validation and not-found errors carry safe, user-facing text (Program.cs answers 400 / 404).
            if (executed.Exception is BoutiquePOS.Application.Common.Exceptions.ValidationException invalid && !executed.ExceptionHandled)
            {
                await OperationJournal.FailedAsync(db, tenant.TenantId, OperationType, key!, StatusCodes.Status400BadRequest,
                    "validation_failed", string.Join(" ", invalid.Errors.SelectMany(e => e.Value)), CancellationToken.None);
                return;
            }
            if (executed.Exception is BoutiquePOS.Application.Common.Exceptions.NotFoundException missing && !executed.ExceptionHandled)
            {
                await OperationJournal.FailedAsync(db, tenant.TenantId, OperationType, key!, StatusCodes.Status404NotFound,
                    "not_found", missing.Message, CancellationToken.None);
                return;
            }
            if (executed.Exception is not null && !executed.ExceptionHandled)
            {
                await OperationJournal.FailedAsync(db, tenant.TenantId, OperationType, key!, StatusCodes.Status500InternalServerError,
                    "server_error", "Unexpected server error. Give the correlation ID to support.", CancellationToken.None);
                return;
            }

            var status = (executed.Result as IStatusCodeActionResult)?.StatusCode ?? StatusCodes.Status200OK;
            if (status is >= 200 and < 300)
            {
                await OperationJournal.PostedAsync(db, tenant.TenantId, OperationType, key!, status, CancellationToken.None);
                return;
            }

            var body = (executed.Result as ObjectResult)?.Value;
            await OperationJournal.FailedAsync(db, tenant.TenantId, OperationType, key!, status,
                Read(body, "code") ?? $"http_{status}", Read(body, "error") ?? "The request was refused.", CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Operation journal finish failed for {OperationType}", OperationType);
        }
    }

    // Controllers answer errors as new { error, code }, or ValidationProblemDetails for 400s.
    private static string? Read(object? body, string name)
    {
        if (body is null) return null;
        if (body is ValidationProblemDetails problem)
            return name == "error" ? string.Join(" ", problem.Errors.SelectMany(e => e.Value)) : "validation_failed";
        var property = body.GetType().GetProperty(name);
        return property?.GetValue(body)?.ToString();
    }
}
