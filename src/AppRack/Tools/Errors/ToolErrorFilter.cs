using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AppRack.Tools.Errors;

/// <summary>
/// Wraps every tool call: an exception becomes a <see cref="ToolError"/> with <c>isError: true</c>, so tools only
/// throw and never build error results themselves. The text of unexpected exceptions is logged, never shown to the model.
/// </summary>
public static class ToolErrorFilter
{
    public const string UnexpectedErrorMessage = "An unexpected error occurred.";

    public static McpRequestHandler<CallToolRequestParams, CallToolResult> Create(
        McpRequestHandler<CallToolRequestParams, CallToolResult> next) =>
        async (context, cancellationToken) =>
        {
            try
            {
                return await next(context, cancellationToken);
            }
            catch (Exception exception) when (exception is not McpProtocolException
                && !(exception is OperationCanceledException && cancellationToken.IsCancellationRequested))
            {
                var error = ToError(exception);
                if (error.Code == ToolErrorCodes.InternalError)
                {
                    context.Services?.GetService<ILoggerFactory>()
                        ?.CreateLogger(typeof(ToolErrorFilter).FullName!)
                        .LogError(exception, "Tool {ToolName} failed.", context.Params?.Name);
                }

                return new CallToolResult
                {
                    IsError = true,
                    Content = [new TextContentBlock { Text = error.ToJson() }]
                };
            }
        };

    public static ToolError ToError(Exception exception) => exception switch
    {
        ToolException toolException => toolException.Error,
        // Broken stored data: the message is written by us and helps the user fix the data in the app.
        InvalidDataException => new ToolError
        {
            Code = ToolErrorCodes.InternalError,
            Message = exception.Message,
            Recovery = "do not retry, tell the user the stored data needs to be fixed in the app"
        },
        _ => new ToolError
        {
            Code = ToolErrorCodes.InternalError,
            Message = UnexpectedErrorMessage,
            Recovery = "do not retry, tell the user"
        }
    };
}
