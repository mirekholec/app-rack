using ModelContextProtocol;

namespace AppRack.Tools.Errors;

/// <summary>
/// Throw it from a tool where it cannot continue; <see cref="ToolErrorFilter"/> turns it into a <see cref="ToolError"/>.
/// </summary>
public sealed class ToolException(ToolError error) : McpException(error.Message)
{
    public ToolError Error { get; } = error;

    public static ToolException Validation(string message, string recovery = "provide valid values") =>
        new(new ToolError { Code = ToolErrorCodes.ValidationFailed, Message = message, Recovery = recovery });

    public static ToolException NotFound(string message, string recovery) =>
        new(new ToolError { Code = ToolErrorCodes.ResourceNotFound, Message = message, Recovery = recovery });
}
